package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotEquals
import kotlin.test.assertNull

class MeasuredAudioTest {
    private fun after(saved: Map<String, String>, vararg versions: String) = saved - MeasuredAudio.obsolete(saved, versions.toList())

    private fun numbers(digest: String) = mapOf(MeasuredAudio.numbersKey(digest, true) to "1;1;;;0", MeasuredAudio.numbersKey(digest, false) to "2;1;;;0")
    private fun entry(recording: String, digest: String) = mapOf(MeasuredAudio.recordingKey(recording) to digest) + numbers(digest)

    @Test fun recordings_of_the_same_size_and_time_are_told_apart() {
        for (size in listOf(10, 4096, 65_536, 65_537, 3_000_000)) {
            fun audio(change: Int) = ByteArray(size) { if (it % 1000 == 0) change.toByte() else (it * 7).toByte() }
            val version = AudioWork.version("m4a", size.toLong(), 5)!!
            val first = AudioWork.recording(version, audio(1).inputStream())
            assertNotEquals(first, AudioWork.recording(version, audio(2).inputStream()))
            assertEquals(first, AudioWork.recording(version, audio(1).inputStream()))
            // A storage that skips and reads as it likes gives the same.
            val slow = object : java.io.FilterInputStream(audio(1).inputStream()) {
                override fun skip(n: Long) = if (n % 3 == 0L) 0L else super.skip(minOf(n, 700))
                override fun read(b: ByteArray, off: Int, len: Int) = super.read(b, off, minOf(len, 900))
            }
            assertEquals(first, AudioWork.recording(version, slow))
            assertEquals(version, AudioWork.versionOf(first))
        }
    }

    @Test fun what_belongs_to_a_recording_stays_whatever_it_is_called() {
        assertEquals(emptySet(), MeasuredAudio.obsolete(entry("m4a-100-5-ab", "AA"), listOf("m4a-100-5", "wav-7-7")))
    }

    @Test fun deleted_edited_and_replaced_recordings_leave_nothing_behind() {
        val kept = entry("m4a-100-5-ab", "AA")
        val saved = kept + entry("m4a-200-6-ab", "BB") + entry("m4a-300-7-ab", "CC")
        assertEquals(kept, after(saved, "m4a-100-5", "m4a-201-9"))
        assertEquals(emptyMap(), after(saved))   // another folder without these recordings
    }

    @Test fun numbers_go_with_the_last_recording_that_has_this_audio() {
        val saved = entry("m4a-100-5-ab", "AA") + entry("m4a-100-8-ab", "AA")
        assertEquals(entry("m4a-100-8-ab", "AA"), after(saved, "m4a-100-8"))
    }

    @Test fun one_of_two_with_the_same_size_and_time_is_deleted() {
        val saved = entry("m4a-100-5-ab", "AA") + entry("m4a-100-5-cd", "BB")
        assertEquals(saved, after(saved, "m4a-100-5", "m4a-100-5"))
        assertEquals(emptyMap(), after(saved, "m4a-100-5"))   // measured again: which one is gone is not known
    }

    @Test fun the_quick_answer_only_comes_when_there_is_no_doubt() {
        val one = entry("m4a-100-5-ab", "AA")
        assertEquals("AA", MeasuredAudio.likelyDigest(one, "m4a-100-5"))
        assertNull(MeasuredAudio.likelyDigest(one, "m4a-100-6"))
        assertNull(MeasuredAudio.likelyDigest(one + entry("m4a-100-5-cd", "BB"), "m4a-100-5"))
    }

    @Test fun older_rules_and_older_keys_go() {
        val saved = entry("m4a-100-5-ab", "AA") + mapOf("a2|AA|1" to "1", "s|m4a-100-5" to "AA", "s|2026 - Idee.m4a|100|5" to "AA")
        assertEquals(entry("m4a-100-5-ab", "AA"), after(saved, "m4a-100-5"))
    }

    @Test fun a_file_without_size_or_time_has_no_version() {
        assertNull(AudioWork.version("m4a", 0, 5))
        assertNull(AudioWork.version("m4a", 100, 0))
        assertEquals("m4a-100-5", AudioWork.version("M4A", 100, 5))
    }
}
