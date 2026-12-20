package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class AnnotationsTest {
    @Test fun soundsWithoutWordsCountAsNoSpeech() {
        for (t in listOf("[BLANK_AUDIO]", "[Musik]", "[(\"Musik\"?)]", " [Musik]  (Lachen) *Seufzen* ♪♪ ", "(Räuspern)")) {
            assertTrue(Annotations.isNoSpeech(t), t)
        }
    }

    @Test fun wordsAndUnclearMarksStay() {
        assertEquals("Termin am (\"Montag\"?) verschieben.", Annotations.strip("[Musik] Termin am (\"Montag\"?) verschieben."))
        assertFalse(Annotations.isNoSpeech("Ja (\"gut\"?)"))
    }

    @Test fun aTitleWithoutLettersBecomesNote() {
        assertEquals("Note", HeuristicTitle.generate("[] ..."))
        assertNull(TextTasks.cleanTitle("[ ]"))
    }
}
