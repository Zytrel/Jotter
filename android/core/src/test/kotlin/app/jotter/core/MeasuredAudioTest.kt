package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class MeasuredAudioTest {
    private fun after(saved: Map<String, String>, vararg versions: String): Map<String, String> {
        val next = saved.toMutableMap()
        for ((key, value) in MeasuredAudio.tidy(saved, versions.toList())) if (value == null) next.remove(key) else next[key] = value
        return next
    }

    private fun entry(version: String, digest: String) =
        mapOf(MeasuredAudio.versionKey(version) to digest, MeasuredAudio.numbersKey(digest, true) to "1;1;;;0", MeasuredAudio.numbersKey(digest, false) to "2;1;;;0")

    @Test fun what_belongs_to_a_recording_stays_whatever_it_is_called() {
        val saved = entry("m4a-100-5", "AA")
        assertEquals(emptyMap(), MeasuredAudio.tidy(saved, listOf("m4a-100-5", "wav-7-7")))
    }

    @Test fun deleted_edited_and_replaced_recordings_leave_nothing_behind() {
        val kept = entry("m4a-100-5", "AA")
        val saved = kept + entry("m4a-200-6", "BB") + entry("m4a-300-7", "CC")
        assertEquals(kept, after(saved, "m4a-100-5", "m4a-201-9"))
        assertEquals(emptyMap(), after(saved))   // another folder without these recordings
    }

    @Test fun numbers_go_with_the_last_recording_that_has_this_audio() {
        val saved = entry("m4a-100-5", "AA") + entry("m4a-100-8", "AA")
        assertEquals(entry("m4a-100-8", "AA"), after(saved, "m4a-100-8"))
    }

    @Test fun older_rules_and_unknown_keys_go() {
        val saved = entry("m4a-100-5", "AA") + mapOf("a2|AA|1" to "1", "something" to "2")
        assertEquals(entry("m4a-100-5", "AA"), after(saved, "m4a-100-5"))
    }

    @Test fun entries_with_a_name_in_them_are_taken_over() {
        val numbers = entry("m4a-100-5", "AA") - MeasuredAudio.versionKey("m4a-100-5")
        for (old in listOf("s|2026 - Idee.m4a|100|5", "s|" + AudioWork("content://tree/one").stamp("a|b.m4a", 100, 5))) {
            assertEquals(entry("m4a-100-5", "AA"), after(numbers + (old to "AA"), "m4a-100-5"))
            assertEquals(emptyMap(), after(numbers + (old to "AA"), "m4a-100-6"))
        }
    }

    @Test fun a_file_without_size_or_time_has_no_version() {
        assertNull(AudioWork.version("m4a", 0, 5))
        assertNull(AudioWork.version("m4a", 100, 0))
        assertEquals("m4a-100-5", AudioWork.version("M4A", 100, 5))
    }
}
