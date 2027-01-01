package app.jotter.core

import app.jotter.core.SharedCases.bool
import app.jotter.core.SharedCases.double
import app.jotter.core.SharedCases.expect
import app.jotter.core.SharedCases.format
import app.jotter.core.SharedCases.int
import app.jotter.core.SharedCases.isNull
import app.jotter.core.SharedCases.long
import app.jotter.core.SharedCases.near
import app.jotter.core.SharedCases.runs
import app.jotter.core.SharedCases.signal
import app.jotter.core.SharedCases.str
import app.jotter.core.SharedCases.strings
import app.jotter.core.SharedCases.time
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import org.junit.jupiter.api.DynamicTest
import org.junit.jupiter.api.TestFactory
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.fail

/** Names, note ids and the audio rules, from testdata/shared (the Windows tests run the same cases). */
class SharedCoreTest {
    @TestFactory fun noteNaming(): List<DynamicTest> = SharedCases.tests(
        "note-naming.json", "isAlreadyNamed", "timeFromFileName", "build", "nextCounter", "renamedFor", "recordingKey", "titleOf", "sanitizeTitle",
    ) { section, c ->
        when (section) {
            "isAlreadyNamed" -> NoteNaming.isAlreadyNamed(str(c["name"])!!).let { assertEquals(bool(expect(c, it)), it) }
            "timeFromFileName" -> format(NoteNaming.timeFromFileName(str(c["name"])!!)).let { assertEquals(str(expect(c, it)), it) }
            "build" -> NoteNaming.build(time(c["time"]), int(c["counter"]), str(c["title"])!!).let { assertEquals(str(expect(c, it)), it) }
            "nextCounter" -> NoteNaming.nextCounter(time(c["time"]), strings(c["existing"])).let { assertEquals(int(expect(c, it)), it) }
            "renamedFor" -> NoteNaming.renamedFor(str(c["old"])!!, str(c["title"])!!, strings(c["others"]), time(c["fallback"]))
                .let { assertEquals(str(expect(c, it)), it) }
            "recordingKey" -> NoteNaming.recordingKey(str(c["name"])!!).let { assertEquals(str(expect(c, it)), it) }
            "titleOf" -> NoteNaming.titleOf(str(c["name"])!!).let { assertEquals(str(expect(c, it)), it) }
            "sanitizeTitle" -> NoteNaming.sanitizeTitle(str(c["title"])!!).let { assertEquals(str(expect(c, it)), it) }
            else -> fail("Unknown section $section")
        }
    }

    @org.junit.jupiter.api.Test fun transcriptSource() {
        val all = SharedCases.file("transcript-source.json")
        fun cases(section: String) = all.getValue(section).jsonArray.map { it.jsonObject }
        for (c in cases("property")) assertEquals(str(c["expected"]), TranscriptSource.fromProperty(str(c["value"]), str(c["md5"])!!)?.encode())
        for (c in cases("details")) assertEquals(str(c["expected"]), TranscriptSource.decode(str(c["source"]))!!.details)
        for (c in cases("toProperty")) assertEquals(str(c["expected"]), TranscriptSource.toProperty(str(c["md5"])!!, TranscriptSource.decode(str(c["source"]))!!))
        for (c in cases("stamp")) assertEquals(str(c["expected"]), TranscriptSource.noteStamp(str(c["name"])!!))
        for (c in cases("titleKey")) assertEquals(str(c["expected"]), TranscriptSource.titleKey(str(c["name"])!!))
        for (c in cases("decide")) assertEquals(str(c["expected"]),
            TranscriptSource.decide(TranscriptSource.decode(str(c["local"])), bool(c["dirty"]), TranscriptSource.decode(str(c["remote"]))).name)
    }

    @org.junit.jupiter.api.Test fun annotationRules() {
        for (c in SharedCases.file("annotations.json").getValue("strip").jsonArray.map { it.jsonObject })
            assertEquals(str(c["expect"]), Annotations.strip(str(c["text"])!!))
    }

    @org.junit.jupiter.api.Test fun unclearPassages() {
        for (c in SharedCases.file("annotations.json").getValue("unclear").jsonArray.map { it.jsonObject }) {
            var text = str(c["text"])!!
            val found = UnclearPassages.find(text)
            assertEquals(c.getValue("passages").jsonArray.map { it.jsonObject }.map { str(it["passage"]) to str(it["keep"]) },
                found.map { text.substring(it.start, it.end) to it.keep }, str(c["case"]))
            for (p in found.asReversed()) text = text.replaceRange(p.start, p.end, p.keep)
            assertEquals(str(c["accepted"]), text, str(c["case"]))
        }
    }

    @org.junit.jupiter.api.Test fun titleRules() {
        val all = SharedCases.file("titles.json")
        for (c in all.getValue("clean").jsonArray.map { it.jsonObject })
            assertEquals(str(c["expect"]), TextTasks.cleanTitle(str(c["raw"])))
        for (c in all.getValue("usable").jsonArray.map { it.jsonObject })
            assertEquals(bool(c["expect"]), TextTasks.isUsableTitle(str(c["title"])!!, str(c["transcript"])!!), str(c["case"]))
    }

    @org.junit.jupiter.api.Test fun recordedDate() {
        val all = SharedCases.file("recorded-date.json")
        fun cases(section: String) = all.getValue(section).jsonArray.map { it.jsonObject }
        fun at(e: kotlinx.serialization.json.JsonElement?) = str(e)?.let(java.time.LocalDateTime::parse)
        val utc = java.time.ZoneOffset.UTC
        for (c in cases("decode")) assertEquals(str(c["expected"]), RecordedDate.decode(str(c["value"]))?.let(RecordedDate::encode), str(c["value"]))
        for (c in cases("toFix")) assertEquals(str(c["expected"]), RecordedDate.toFix(str(c["file"])!!, at(c["changed"]), at(c["latest"])!!), str(c["case"]))
        for (c in cases("age"))
            assertEquals(at(c["expected"]), OldRecordings.recordedAt(str(c["name"])!!, at(c["fileTime"])!!.toInstant(utc).toEpochMilli(), utc, at(c["stored"])), str(c["case"]))
    }

    @org.junit.jupiter.api.Test fun starRules() {
        val all = SharedCases.file("stars.json")
        fun cases(section: String) = all.getValue(section).jsonArray.map { it.jsonObject }
        for (c in cases("decode")) assertEquals(str(c["expected"]), Star.decode(str(c["value"]))?.encode())
        for (c in cases("decide")) assertEquals(str(c["expected"]), Star.decide(Star.decode(str(c["local"])), Star.decode(str(c["remote"]))).name)
    }

    @org.junit.jupiter.api.Test fun cloudUse() {
        for (c in SharedCases.file("cloud-use.json").getValue("goesOnline").jsonArray.map { it.jsonObject }) {
            val ms = c["seconds"]?.takeUnless(::isNull)?.let { (double(it) * 1000).toLong() }
            assertEquals(bool(c["expect"]), CloudUse.goesOnline(bool(c["online"]), bool(c["longOnly"]), ms), c.toString())
        }
    }

    @org.junit.jupiter.api.Test fun cloudFailure() {
        for (c in SharedCases.file("cloud-failure.json").getValue("status").jsonArray.map { it.jsonObject }) {
            assertEquals(str(c["expect"]), CloudFailure.ofStatus(int(c["status"]), str(c["body"])!!).name)
            assertEquals(str(c["noGeminiCredit"]) == "true", CloudFailure.noGeminiCredit("Gemini API returned ${int(c["status"])}: ${str(c["body"])}"))
        }
        assertEquals(CloudFailure.Offline, CloudFailure.of(java.net.UnknownHostException("api")))
        assertEquals(CloudFailure.Busy, CloudFailure.of(java.net.SocketTimeoutException()))
        assertEquals(CloudFailure.Rejected, CloudFailure.of(ApiException("Transcription API returned no text.")))
        assertEquals(listOf(2L, 5L, 15L, 30L, 60L, 60L), (1..6).map { CloudFailure.waitMinutes(it) })
        assertEquals(null, CloudFailure.waitMinutes(CloudFailure.MAX_ATTEMPTS))
        // With a network that does not reach the service, tries cost no quota and never stop, but they get rarer.
        assertEquals(listOf(10L, 20L, 40L, 60L, 60L, 60L), listOf(1, 2, 3, 4, 5, 100).map { CloudFailure.offlineWaitMinutes(it) })
        // A run ends at the second try in a row that did not get through; anything the service answered starts the count again.
        fun endsAt(vararg tries: CloudFailure?) = OutageWatch().let { watch -> tries.indexOfFirst { watch.endsRun(it) } }
        assertEquals(1, endsAt(CloudFailure.Offline, CloudFailure.Offline, CloudFailure.Offline))
        assertEquals(-1, endsAt(CloudFailure.Offline, null, CloudFailure.Offline, CloudFailure.Rejected, CloudFailure.Offline))
        assertEquals(-1, endsAt(CloudFailure.Busy, CloudFailure.Busy, CloudFailure.Account, CloudFailure.Account))
        assertEquals(4, endsAt(null, CloudFailure.Offline, CloudFailure.Busy, CloudFailure.Offline, CloudFailure.Offline))
    }

    @org.junit.jupiter.api.Test fun noteInfo() {
        val all = SharedCases.file("note-info.json")
        fun cases(section: String) = all.getValue(section).jsonArray.map { it.jsonObject }
        fun locale(c: kotlinx.serialization.json.JsonObject) = if (bool(c["german"])) java.util.Locale.GERMANY else java.util.Locale.US
        for (c in cases("formatName")) assertEquals(str(c["expected"]), NoteInfo.formatName(str(c["extension"])!!, str(c["codec"])))
        for (c in cases("size")) assertEquals(str(c["expected"]), NoteInfo.size(long(c["bytes"]), locale(c)))
        for (c in cases("averageBitrate")) assertEquals(str(c["expected"]), NoteInfo.averageBitrate(long(c["bytes"]), long(c["durationMs"]))?.let { NoteInfo.bitrate(it) })
        for (c in cases("sampleRate")) assertEquals(str(c["expected"]), NoteInfo.sampleRate(int(c["hertz"]), locale(c)))
        for (c in cases("channels")) assertEquals(str(c["expected"]), NoteInfo.channels(int(c["count"])))
    }

    @TestFactory fun noteIds(): List<DynamicTest> = SharedCases.tests("note-ids.json", "settle", "valid", "freeName", "transcriptName", "isTranscript") { section, c ->
        when (section) {
            "settle" -> {
                val files = c.getValue("files").jsonArray.map { f ->
                    val a = f.jsonArray
                    NoteIds.Item(str(a[0])!!, str(a[1])!!, 1_000_000 + long(a[2]) * 60_000, str(a[3])!!)
                }
                var n = 0
                val actual = NoteIds.settle(files) { "new" + ++n }
                val expected = expect(c, actual).jsonObject.mapValues { str(it.value)!! }
                assertEquals(expected.toSortedMap(), actual.toSortedMap())
            }
            "valid" -> NoteIds.valid(str(c["id"])).let { assertEquals(bool(expect(c, it)), it) }
            "freeName" -> NoteIds.freeName(str(c["name"])!!, strings(c["taken"]).map { it.lowercase() }.toSet()).let { assertEquals(str(expect(c, it)), it) }
            "transcriptName" -> NoteIds.transcriptName(str(c["audio"])!!).let { assertEquals(str(expect(c, it)), it) }
            "isTranscript" -> NoteIds.isTranscript(str(c["name"])!!).let { assertEquals(bool(expect(c, it)), it) }
            else -> fail("Unknown section $section")
        }
    }

    @TestFactory fun listeningRules(): List<DynamicTest> = SharedCases.tests("listening.json", "pauses", "skips", "move", "paragraphs", "follow", "timedWords") { section, c ->
        fun words() = c.getValue("words").jsonArray.map { TimedWord(int(it.jsonArray[0]), str(it.jsonArray[1])!!) }
        // A pause ends before its second number, as on Windows.
        fun ranges(e: JsonElement) = e.jsonArray.map { int(it.jsonArray[0]) until int(it.jsonArray[1]) }
        when (section) {
            "pauses" -> Pauses.find(signal(c["levels"])).let { found -> assertEquals(ranges(expect(c, found.map { it.first to it.last + 1 })), found) }
            "skips" -> SilenceSkip.find(signal(c["levels"])).let { found -> assertEquals(ranges(expect(c, found.map { it.first to it.last + 1 })), found) }
            "move" -> SilenceSkip.move(int(c["at"]), int(c["by"]), ranges(c.getValue("skips"))).let { assertEquals(int(expect(c, it)), it) }
            "paragraphs" -> Pauses.paragraphs(str(c["text"])!!, words(), ranges(c.getValue("pauses"))).let { assertEquals(str(expect(c, it)), it) }
            "follow" -> {
                val text = str(c["text"])!!
                TextFollow(text, words(), long(c["duration"])).at(int(c["at"]))?.let { text.substring(it) }.let { assertEquals(str(expect(c, it)), it) }
            }
            "timedWords" -> {
                val tokens = c.getValue("tokens").jsonArray.map { it.jsonArray }
                val joined = timedWords(tokens.map { str(it[0])!! }.toTypedArray(), tokens.map { double(it[1]).toFloat() }.toFloatArray(), int(c["offset"])).map { it.startMs to it.word }
                assertEquals(expect(c, joined).jsonArray.map { int(it.jsonArray[0]) to str(it.jsonArray[1])!! }, joined)
            }
            else -> fail("Unknown section $section")
        }
    }

    @TestFactory fun audioRules(): List<DynamicTest> = SharedCases.tests("audio.json", "silenceTrim", "computeGain", "speechGain", "clickFilter", "gainAt", "stockPhrase", "hasSound") { section, c ->
        when (section) {
            "silenceTrim" -> {
                val keep = SilenceTrim.range(signal(c["rms"]))
                val expected = expect(c, keep)
                if (isNull(expected)) { assertNull(keep); return@tests }
                assertNotNull(keep)
                near(double(expected.jsonArray[0]), keep.first, 1e-9, "start")
                near(double(expected.jsonArray[1]), keep.second, 1e-9, "end")
            }
            "computeGain" -> Loudness.computeGain(double(c["sumOfSquares"]), double(c["peak"]).toFloat(), long(c["samples"]))
                .let { near(double(expect(c, it)), it, 1e-9, "gain") }
            "speechGain" -> {
                val squares = mutableListOf<Double>(); val samples = mutableListOf<Int>(); val peaks = mutableListOf<Float>()
                for (w in c.getValue("windows").jsonArray) {
                    val a = w.jsonArray
                    repeat(int(a[3])) { squares += double(a[0]); samples += int(a[1]); peaks += double(a[2]).toFloat() }
                }
                val keep = c["keep"]?.takeUnless(::isNull)?.jsonArray?.let { double(it[0]) to double(it[1]) }
                Loudness.speechGain(squares.toDoubleArray(), samples.toIntArray(), peaks.toFloatArray(), keep, bool(c["trimmed"]))
                    .let { near(double(expect(c, it)), it, 1e-9, "gain") }
            }
            "clickFilter" -> {
                val rms = mutableListOf<Float>(); val steps = mutableListOf<Float>()
                for (w in c.getValue("windows").jsonArray) {
                    val a = w.jsonArray
                    repeat(int(a[2])) { rms += double(a[0]).toFloat(); steps += double(a[1]).toFloat() }
                }
                val gains = ClickFilter.gains(rms.toFloatArray(), steps.toFloatArray(), int(c["rate"]))
                val expected = expect(c, gains?.let(::runs))
                if (isNull(expected)) { assertNull(gains); return@tests }
                assertNotNull(gains)
                var at = 0
                for (r in expected.jsonArray) repeat(int(r.jsonArray[1])) { near(double(r.jsonArray[0]), gains[at].toDouble(), 1e-6, "gain of window $at"); at++ }
                assertEquals(at, gains.size)
            }
            "gainAt" -> {
                val gains = c.getValue("gains").jsonArray.map { double(it).toFloat() }.toFloatArray()
                ClickFilter.gainAt(gains, long(c["frame"]), int(c["windowFrames"])).toDouble().let { near(double(expect(c, it)), it, 1e-6, "gain") }
            }
            "stockPhrase" -> PhantomText.isStockPhrase(str(c["text"])!!).let { assertEquals(bool(expect(c, it)), it) }
            "hasSound" -> PhantomText.hasSound(signal(c["rms"])).let { assertEquals(bool(expect(c, it)), it) }
            else -> fail("Unknown section $section")
        }
    }
}
