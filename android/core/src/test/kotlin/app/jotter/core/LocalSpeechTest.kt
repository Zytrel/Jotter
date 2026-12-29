package app.jotter.core

import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okio.Buffer
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.security.MessageDigest
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class LocalSpeechTest {
    @Test fun resamplingIsTheSameInOneBlockOrMany() {
        val stereo = ShortArray(44_100 * 2) { (it % 500).toShort() }
        val whole = SpeechResampler(44_100, 2).feed(stereo)
        val resampler = SpeechResampler(44_100, 2)
        val split = stereo.toList().chunked(777).flatMap { resampler.feed(it.toShortArray()).toList() }
        assertEquals(SPEECH_RATE, whole.size)
        assertContentEquals(whole, split.toShortArray())
        assertEquals(SPEECH_RATE, SpeechResampler(8_000, 1).feed(ShortArray(8_000)).size)
    }

    @Test fun longSoundIsCutIntoPiecesWithoutLoss() {
        val sound = ShortArray(70 * SPEECH_RATE) { if (it / SPEECH_RATE == 22) 0 else 1000 }
        val pieces = mutableListOf<ShortArray>()
        val cutter = SpeechPieces { pieces += it }
        sound.toList().chunked(1234).forEach { cutter.feed(it.toShortArray()) }
        cutter.finish()
        assertEquals(sound.size, pieces.sumOf { it.size })
        assertTrue(pieces.all { it.size <= 28 * SPEECH_RATE })
        assertEquals(22, pieces.first().size / SPEECH_RATE)   // cut in the quiet second
    }

    @Test fun aPauseEndsAPhrase() {
        val said = mutableListOf<Int>()
        val phrases = SpeechPhrases { said += it.size }
        val loud = ShortArray(1600) { 3000 }
        val silent = ShortArray(1600)
        repeat(10) { phrases.feed(silent) }
        assertTrue(said.isEmpty())
        repeat(10) { phrases.feed(loud) }
        repeat(6) { phrases.feed(silent) }
        assertEquals(listOf((3 + 10 + 6) * 1600), said)
    }

    @Test fun quietSpeechIsAPhraseAndQuietNoiseIsNot() {
        val said = mutableListOf<Int>()
        val phrases = SpeechPhrases { said += it.size }
        fun tone(level: Int) = ShortArray(1600) { if (it % 2 == 0) level.toShort() else (-level).toShort() }
        repeat(100) { phrases.feed(tone(12)) }
        assertEquals(0, phrases.open)
        repeat(10) { phrases.feed(tone(80)) }
        assertEquals(phrases.open, phrases.peek().size)
        assertTrue(phrases.open >= 10 * 1600)
        repeat(6) { phrases.feed(tone(12)) }
        assertEquals(1, said.size)
        assertEquals(0, phrases.open)
    }

    @Test fun theModelWritesAloneWhileAndroidIsSilent() {
        val text = LiveText()
        assertTrue(text.isEmpty)
        text.modelHears("Zwischen zweiundzwanzig")
        assertEquals("Zwischen zweiundzwanzig", show(text.parts()))
        text.modelHeard("Zwischen zweiundzwanzig und elf Uhr.")
        text.modelHears("Ein Feuer")
        assertTrue(text.modelAlone)
        assertEquals("Zwischen zweiundzwanzig und elf Uhr. Ein Feuer", show(text.parts()))
    }

    @Test fun theModelChecksAndroidWhileBothWrite() {
        val text = LiveText()
        text.androidHears("die Burg hat")
        text.androidHeard("die Burg hat zwei")
        text.modelHeard("Die Wurst hat zwei.")
        assertFalse(text.modelAlone)
        text.androidHears("Enden")
        assertFalse(text.modelAlone)
        assertEquals("die [Burg|Wurst] hat zwei Enden", show(text.parts()))
    }

    @Test fun androidStoppingOnTheWayLosesNothing() {
        val text = LiveText()
        text.androidHeard("eins zwei")
        text.modelHeard("eins zwei")
        text.modelHeard("drei vier fünf sechs")
        assertEquals("eins zwei drei vier fünf sechs", show(text.parts()))
    }

    @Test fun draftsLeaveASlowPhoneTimeForTheRest() {
        val pace = DraftPace()
        assertFalse(pace.due(1000, SPEECH_RATE / 2))
        assertTrue(pace.due(1000, SPEECH_RATE))
        pace.tried(SPEECH_RATE, 1000, 4000)
        assertFalse(pace.due(9000, 5 * SPEECH_RATE))
        assertTrue(pace.due(10_000, 5 * SPEECH_RATE))
        assertFalse(pace.due(10_000, SPEECH_RATE))
        pace.nextPhrase()
        assertTrue(pace.due(10_000, SPEECH_RATE))
    }

    private fun show(parts: List<HeardPart>) = parts.joinToString(" ") { if (it.other == null) it.text else "[${it.text}|${it.other}]" }

    @Test fun differencesAreWords() {
        assertEquals("die [Burg|Wurst] hat zwei.", show(HeardCompare.compare("die Burg hat zwei.", "Die Wurst hat zwei")))
    }

    @Test fun theTailStillBeingSpokenIsNotADifference() {
        assertEquals("die [Burg|Wurst] hat zwei Enden und", show(HeardCompare.preview("die Burg hat zwei Enden und", "die Wurst hat zwei")))
    }

    @Test fun aLongTextShowsOnlyItsEnd() {
        val base = (1..300).joinToString(" ") { "w$it" }
        val shown = show(HeardCompare.preview(base, base, window = 5))
        assertEquals("w296 w297 w298 w299 w300", shown)
    }

    private fun sha(bytes: ByteArray) = MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }

    @Test fun downloadGoesOnWhereItStoppedAndChecksTheSum() {
        val content = ByteArray(5000) { it.toByte() }
        val server = MockWebServer()
        server.start()
        val dir = Files.createTempDirectory("model").toFile()
        try {
            val download = ModelDownload(listOf(ModelFile("a.bin", 5000, sha(content))), server.url("/").toString())
            File(dir, "a.bin.part").writeBytes(content.copyOf(2000))
            server.enqueue(MockResponse().setResponseCode(206).setBody(Buffer().write(content, 2000, 3000)))
            assertFalse(download.installed(dir))
            download.run(dir)
            assertEquals("bytes=2000-", server.takeRequest().getHeader("Range"))
            assertContentEquals(content, File(dir, "a.bin").readBytes())
            assertTrue(download.installed(dir))

            File(dir, "a.bin").delete()
            server.enqueue(MockResponse().setBody(Buffer().write(ByteArray(5000))))
            assertFailsWith<IOException> { download.run(dir) }
            assertFalse(File(dir, "a.bin").exists())
            assertFalse(File(dir, "a.bin.part").exists())
        } finally {
            server.shutdown()
            dir.deleteRecursively()
        }
    }
}
