package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class AudioWorkTest {
    private val first = AudioWork("content://tree/one")
    private val other = AudioWork("content://tree/one/child")

    @Test fun equal_or_missing_metadata_does_not_merge_work() {
        assertNotEquals(first.key("one.m4a"), first.key("two.m4a"))
        assertNotEquals(first.key("one.m4a"), other.key("one.m4a"))
        assertNotEquals(first.stamp("one.m4a", 0, 0), other.stamp("one.m4a", 0, 0))
    }

    @Test fun cleanup_keeps_the_other_folder_and_discards_ambiguous_legacy_flags() {
        val saved = mapOf(first.key("one.m4a") to "A", first.key("gone.m4a") to "B", other.key("two.m4a") to "C", "100|20" to true)
        assertEquals(setOf(first.key("gone.m4a"), "100|20"), first.obsolete(saved, sequenceOf("one.m4a")))
        assertEquals(setOf(other.key("two.m4a"), "100|20"), other.obsolete(saved, emptySequence()))
    }

    @Test fun only_the_uploaded_recording_can_receive_deferred_edits() {
        assertTrue(AudioWork.canEdit(true, false, "original", "original"))
        assertFalse(AudioWork.canEdit(true, false, "original", "replacement"))
        assertFalse(AudioWork.canEdit(true, false, null, "unrelated"))
        assertTrue(AudioWork.canEdit(false, false, null, "new"))
        assertTrue(AudioWork.canEdit(true, true, null, "requested"))
    }

    @Test fun an_edit_that_keeps_failing_is_given_up_after_three_tries() {
        val once = AudioWork.afterFailure("ABC")
        assertEquals("ABC|1", once)
        assertEquals("ABC", AudioWork.digestOf(once!!))
        val twice = AudioWork.afterFailure(once)
        assertEquals("ABC|2", twice)
        assertNull(AudioWork.afterFailure(twice!!))
        assertEquals("ABC", AudioWork.digestOf("ABC"))
    }
}
