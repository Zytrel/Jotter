package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.jupiter.api.DynamicTest
import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import kotlin.math.abs
import kotlin.test.assertTrue
import kotlin.test.fail

/**
 * Reads the test cases under testdata/shared, which the Windows tests (SharedCases.cs) run against Jotter.Core as well: both apps
 * must give the same answers. See testdata/shared/README.md.
 */
internal object SharedCases {
    val folder: File = generateSequence(File("").absoluteFile) { it.parentFile }
        .map { File(it, "testdata/shared") }.firstOrNull { it.isDirectory }
        ?: error("testdata/shared not found above ${File("").absolutePath}")

    private val files = mutableMapOf<String, JsonObject>()

    fun file(name: String): JsonObject = synchronized(files) {
        files.getOrPut(name) { Json.parseToJsonElement(File(folder, name).readText()).jsonObject }
    }

    /** One dynamic test per case of each section, named like the Windows theory. */
    fun tests(file: String, vararg sections: String, run: (section: String, case: JsonObject) -> Unit): List<DynamicTest> =
        sections.flatMap { section ->
            file(file).getValue(section).jsonArray.mapIndexed { i, c ->
                DynamicTest.dynamicTest("$section $i: ${label(c)}") { run(section, c.jsonObject) }
            }
        }

    private fun label(c: JsonElement): String {
        if (c is JsonObject) for (key in listOf("case", "name", "old", "title", "id", "audio")) {
            val v = c[key]
            if (v is JsonPrimitive && v.isString) return v.content
        }
        return c.toString()
    }

    /** The expected value of a case; a case without one fails and shows what it got, to fill it in. */
    fun expect(c: JsonObject, actual: Any?): JsonElement {
        if ("expect" !in c) fail("No expected value. This implementation gives: ${show(actual)}")
        return c.getValue("expect")
    }

    private fun show(v: Any?): String = when (v) {
        null -> "null"
        is String -> JsonPrimitive(v).toString()
        is Pair<*, *> -> "[${v.first}, ${v.second}]"
        is Map<*, *> -> v.entries.joinToString(", ", "{", "}") { "\"${it.key}\": ${show(it.value)}" }
        is List<*> -> v.joinToString(", ", "[", "]") { show(it) }
        else -> v.toString()
    }

    private val minute = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm")
    fun time(e: JsonElement?): LocalDateTime = LocalDateTime.parse(e!!.jsonPrimitive.content, minute)
    fun format(t: LocalDateTime?): String? = t?.format(minute)
    fun str(e: JsonElement?): String? = if (e == null || e is JsonNull) null else e.jsonPrimitive.content
    fun strings(e: JsonElement?): List<String> = e!!.jsonArray.map { it.jsonPrimitive.content }
    fun int(e: JsonElement?) = e!!.jsonPrimitive.int
    fun long(e: JsonElement?) = e!!.jsonPrimitive.long
    fun double(e: JsonElement?) = e!!.jsonPrimitive.double
    fun bool(e: JsonElement?) = e!!.jsonPrimitive.boolean
    fun isNull(e: JsonElement?) = e == null || e is JsonNull

    /** A run-length signal: parts of [level, windows] or {"pattern": [[level, windows], ...], "windows": n}, then "set", then "scale". */
    fun signal(e: JsonElement?): FloatArray {
        val o = e!!.jsonObject
        val w = mutableListOf<Float>()
        for (part in o.getValue("parts").jsonArray) {
            if (part is JsonArray) { repeat(int(part[1])) { w += double(part[0]).toFloat() }; continue }
            val pattern = part.jsonObject.getValue("pattern").jsonArray.flatMap { r -> List(int(r.jsonArray[1])) { double(r.jsonArray[0]).toFloat() } }
            repeat(int(part.jsonObject["windows"])) { w += pattern[it % pattern.size] }
        }
        o["set"]?.jsonArray?.forEach { s ->
            val at = int(s.jsonArray[0])
            val start = if (at < 0) w.size + at else at
            s.jsonArray[1].jsonArray.forEachIndexed { i, v -> w[start + i] = double(v).toFloat() }
        }
        o["scale"]?.let { scale -> val f = double(scale).toFloat(); for (i in w.indices) w[i] = w[i] * f }
        return w.toFloatArray()
    }

    /** Gains as run-length pairs [gain, windows] with the gain rounded to 6 places, as the expected values hold them. */
    fun runs(gains: FloatArray): List<List<Any>> {
        val runs = mutableListOf<MutableList<Any>>()
        for (g in gains) {
            val r = Math.round(g.toDouble() * 1e6) / 1e6
            if (runs.isNotEmpty() && runs.last()[0] == r) runs.last()[1] = runs.last()[1] as Int + 1 else runs += mutableListOf<Any>(r, 1)
        }
        return runs
    }

    fun near(expected: Double, actual: Double, tolerance: Double, what: String) =
        assertTrue(abs(expected - actual) <= tolerance, "$what: expected $expected, got $actual")
}
