package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals

class PausesTest {
    /** Loudness per window from (seconds, level) stretches. */
    private fun levels(vararg parts: Pair<Double, Float>) =
        parts.flatMap { (seconds, level) -> List((seconds * 1000 / Pauses.WINDOW_MS).toInt()) { level } }.toFloatArray()

    @Test fun findsLongSilencesBetweenSpeech() {
        val sound = levels(3.0 to 0.001f, 2.0 to 0.2f, 0.5 to 0.001f, 2.0 to 0.2f, 2.0 to 0.001f, 2.0 to 0.2f, 3.0 to 0.001f)
        assertEquals(listOf(7500 until 9500), Pauses.find(sound))
    }

    @Test fun aClickDoesNotEndAPause() {
        val sound = levels(1.0 to 0.2f, 1.0 to 0.001f, 0.04 to 0.3f, 1.0 to 0.001f, 1.0 to 0.2f)
        assertEquals(listOf(1000 until 3040), Pauses.find(sound))
    }

    @Test fun silenceHasNoPauses() {
        assertEquals(emptyList(), Pauses.find(FloatArray(500)))
    }

    private val words = listOf(TimedWord(0, "Eins."), TimedWord(3000, "Zwei"), TimedWord(3500, "und"), TimedWord(6000, "drei."))

    @Test fun startsAParagraphAfterASentenceAndAPause() {
        assertEquals("Eins.\n\nZwei und drei.", Pauses.paragraphs("Eins. Zwei und drei.", words, listOf(800..2900)))
    }

    @Test fun leavesAPauseInsideASentence() {
        assertEquals("Eins. Zwei und drei.", Pauses.paragraphs("Eins. Zwei und drei.", words, listOf(3900..5900)))
    }
}
