package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class TranscriptPreviewTest {
    @Test fun normalizesSpacesAndStopsBeforeReadingTheWholeTranscript() {
        val input = ("  One\r\n\t two   " + "x".repeat(100_000)).byteInputStream()
        val preview = input.reader().use(TranscriptPreview::read)
        assertEquals("One two " + "x".repeat(112), preview)
        assertTrue(input.available() > 80_000)
    }

    @Test fun stopsBeforeASplitEmoji() {
        val start = "x".repeat(119)
        assertEquals(start, TranscriptPreview.read((start + "🎙").reader()))
    }
}
