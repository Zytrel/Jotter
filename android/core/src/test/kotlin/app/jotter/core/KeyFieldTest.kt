package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class KeyFieldTest {
    private val stars = KeyField.PLACEHOLDER

    @Test fun aStoredKeyShowsAsAsterisks() {
        assertEquals("******", KeyField.atStart(saved = true))
        assertEquals("", KeyField.atStart(saved = false))
    }

    @Test fun thePlaceholderIsNoKey() {
        assertFalse(KeyField.isNew(stars))
        assertFalse(KeyField.isNew(""))
        assertFalse(KeyField.isNew("  "))
        assertTrue(KeyField.isNew("gsk_1"))
    }

    @Test fun theLineBelowTellsWhatIsStored() {
        assertEquals(KeyField.State.Saved, KeyField.state(saved = true, stars))
        assertEquals(KeyField.State.Saved, KeyField.state(saved = true, ""))   // nothing typed: the stored key stays
        assertEquals(KeyField.State.Pending, KeyField.state(saved = true, "gsk_1"))
        assertEquals(KeyField.State.Pending, KeyField.state(saved = false, "gsk_1"))
        assertEquals(KeyField.State.None, KeyField.state(saved = false, ""))
    }

    @Test fun typingReplacesTheAsterisks() {
        for (at in 0..stars.length) for (typed in listOf("g", "gsk_1", "a*b"))
            assertEquals(typed, KeyField.edited(stars, stars.take(at) + typed + stars.drop(at)), "$typed at $at")
        assertEquals("gsk_1", KeyField.edited(stars, "gsk_1"))   // all selected, then pasted
        assertEquals("gsk_1", KeyField.edited(stars, "**gsk_1*"))   // some selected, then pasted
    }

    @Test fun deletingOneAsteriskDeletesAll() {
        assertEquals("", KeyField.edited(stars, "*****"))
        assertEquals("", KeyField.edited(stars, ""))
    }

    @Test fun whatNobodySeesInTheDotsIsNotSaved() {
        val key = "gsk_0123456789abcdefABCDEF"
        for (pasted in listOf(" $key\n", "\uFEFF$key\u200B", "gsk_01234\u00A056789abc\u00ADdefABCDEF", "gsk_0123456789 \r\nabcdefABCDEF"))
            assertEquals(key, KeyField.clean(pasted))
        assertEquals(key, KeyField.clean(key))
        assertFalse(KeyField.isNew("\u200B"))
    }

    @Test fun laterEditsStayAsTyped() {
        assertEquals("gs", KeyField.edited("g", "gs"))
        assertEquals("", KeyField.edited("g", ""))
        assertEquals("gs", KeyField.edited("g", stars + "gs"))
        assertEquals(stars, KeyField.edited(stars, stars))
    }
}
