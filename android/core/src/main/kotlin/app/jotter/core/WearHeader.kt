package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.int
import kotlinx.serialization.json.long
import java.time.LocalDateTime
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter

/** Header line of the Wear OS hand-off (docs/wear-protocol.md, version 1). */
data class WearHeader(val id: String, val startedAt: OffsetDateTime, val durationMs: Long, val ext: String, val size: Long) {
    /** Recording start as the watch's local time. */
    val localStart: LocalDateTime get() = startedAt.toLocalDateTime()

    companion object {
        const val VERSION = 1
        const val MAX_SIZE = 200L * 1024 * 1024

        /** Throws [IllegalArgumentException] for an unknown version, a bad field or a size out of range. */
        fun parse(line: String): WearHeader {
            val o = try { Json.parseToJsonElement(line.trim()).jsonObject } catch (e: Exception) { throw IllegalArgumentException("Header is not JSON", e) }
            fun str(n: String) = o[n]?.jsonPrimitive?.content ?: throw IllegalArgumentException("Header field $n missing")
            val v = o["v"]?.jsonPrimitive?.int ?: throw IllegalArgumentException("Header field v missing")
            require(v == VERSION) { "Unsupported protocol version $v" }
            val id = str("id")
            require(Regex("""[A-Za-z0-9-]{8,64}""").matches(id)) { "Bad id" }
            val ext = str("ext").lowercase()
            require(Regex("""[a-z0-9]{1,5}""").matches(ext)) { "Bad extension" }
            val size = o["size"]?.jsonPrimitive?.long ?: throw IllegalArgumentException("Header field size missing")
            require(size in 1..MAX_SIZE) { "Size out of range" }
            val started = try { OffsetDateTime.parse(str("startedAt")) } catch (e: Exception) { throw IllegalArgumentException("Bad startedAt", e) }
            val duration = o["durationMs"]?.jsonPrimitive?.long ?: 0L
            return WearHeader(id, started, duration, ext, size)
        }

        private val nameFormat = DateTimeFormatter.ofPattern("yyyy-MM-dd HH-mm")

        /** Placeholder name "Recording YYYY-MM-DD HH-mm" (+ " (2)" ...) that the pipeline later replaces by a title name. */
        fun placeholderName(start: LocalDateTime, taken: Collection<String>): String {
            val base = "Recording " + start.format(nameFormat)
            val lower = taken.map { it.lowercase() }.toSet()
            var name = base
            var i = 2
            while (name.lowercase() in lower) name = "$base ($i)".also { i++ }
            return name
        }
    }
}
