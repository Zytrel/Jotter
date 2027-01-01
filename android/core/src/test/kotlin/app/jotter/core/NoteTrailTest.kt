package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class NoteTrailTest {
    @Test fun delayed_title_requires_the_same_name_and_actual_words() {
        val note = NoteTrail.Version("Draft", 120, 42, "4-99")
        assertTrue(note.canApplyTitle(note.copy(), "Milk", "Milk"))
        assertFalse(note.canApplyTitle(note.copy(name = "Shopping"), "Milk", "Milk"))
        // An edit of the same length can keep the time and the size of the transcript file.
        assertFalse(note.canApplyTitle(note, "Milk", "Mail"))
        assertFalse(note.canApplyTitle(note, "", null))
    }

    @Test fun delayed_title_stays_when_only_the_files_were_written_anew() {
        // An audio edit or a download from Drive while the service is asked: the words the title was made from are still the transcript.
        val note = NoteTrail.Version("Draft", 120, 42, "4-99")
        assertTrue(note.canApplyTitle(note.copy(size = 121), "Milk", "Milk"))
        assertTrue(note.canApplyTitle(note.copy(modified = 43), "Milk", "Milk"))
        assertTrue(note.canApplyTitle(note.copy(transcript = "4-100"), "Milk", "Milk"))
    }

    private val before = listOf("2026-12-03 0505", "2026-12-03 0505 (2) - Second", "2026-12-04 1830 - Buy milk", "Interview")

    @Test fun a_note_that_is_still_there_keeps_its_name() {
        val trail = NoteTrail()
        trail.rename("", "2026-12-03 0505", "2026-12-03 0505 - Refused") { false }
        assertEquals("2026-12-03 0505", trail.find("2026-12-03 0505", before, before))
    }

    @Test fun a_renamed_note_is_followed_over_several_names() {
        val trail = NoteTrail()
        trail.rename("", "Interview", "2026-12-05 0900 - Interview") { true }
        trail.rename("", "2026-12-05 0900 - Interview", "2026-12-05 0900 - Talk") { true }
        assertEquals("2026-12-05 0900 - Talk", trail.find("Interview", before, listOf("2026-12-05 0900 - Talk")))
        assertNull(trail.find("Interview", before, listOf("2026-12-04 1830 - Buy milk")))
    }

    @Test fun a_note_renamed_before_anyone_looked_is_followed_too() {
        val trail = NoteTrail()
        trail.rename("", "2026-12-03 0505", "2026-12-03 0505 - Dentist") { true }
        assertEquals("2026-12-03 0505 - Dentist", trail.find("2026-12-03 0505", emptyList(), listOf("2026-12-03 0505 - Dentist")))
    }

    @Test fun a_title_given_during_the_transcription_stays() {
        assertTrue(NoteNaming.titledSince("2026-12-03 0505", "2026-12-03 0505 - By hand"))
        assertTrue(NoteNaming.titledSince("2026-12-03 0505 - Old", "2026-12-03 0505 - By hand"))
        assertFalse(NoteNaming.titledSince("2026-12-03 0505 - Old", "2026-12-03 0505 - Old"))   // transcribed again: may get a new one
        assertFalse(NoteNaming.titledSince("Recording 2026-12-03 05-05", "2026-12-03 0505"))   // only the date: still wants a title
    }

    @Test fun names_that_go_in_a_circle_end() {
        val trail = NoteTrail()
        trail.rename("", "a", "b") { true }
        trail.rename("", "b", "a") { true }
        assertNull(trail.find("a", listOf("a"), listOf("c")))
    }

    @Test fun a_refused_move_another_folder_and_an_existing_target_do_not_redirect_a_note() {
        val trail = NoteTrail()
        val now = listOf("Draft")
        trail.rename("A", "Interview", "Draft") { false }
        assertNull(trail.find("Interview", before, now, "A"))
        trail.rename("A", "Interview", "Draft") { true }
        assertEquals("Draft", trail.find("Interview", before, now, "A"))
        assertNull(trail.find("Interview", before, now, "B"))
        assertNull(trail.find("Interview", before + "Draft", now, "A"))
    }

    @Test fun slow_work_can_follow_a_rename_but_must_leave_changed_files_alone() {
        val heard = NoteTrail.Version("Interview", 300, 10, "")
        val renamed = heard.copy(name = "Talk", modified = 11)
        assertTrue(heard.canCommit(renamed))
        assertFalse(heard.canCommit(renamed.copy(size = 400)))
        assertFalse(heard.canCommit(heard.copy(modified = 11)))
        val written = heard.copy(transcript = "11-42")
        assertTrue(heard.sameAudio(written))
        assertFalse(heard.canCommit(written))
        assertFalse(written.canCommit(written.copy(transcript = "12-42")))
    }

    @Test fun a_rename_nobody_told_about_is_known_by_date_time_and_counter() {
        val trail = NoteTrail()
        assertEquals("2026-12-03 0505 - Dentist", trail.find("2026-12-03 0505", before, listOf("2026-12-03 0505 - Dentist", "2026-12-03 0505 (2) - Second")))
        assertNull(trail.find("2026-12-03 0505", before, listOf("2026-12-03 0505 (2) - Second")))
        assertNull(trail.find("2026-12-03 0505", before, listOf("2026-12-03 0505 - One", "2026-12-03 0505 - Two")))
        // It was there before under that name: another recording.
        assertNull(trail.find("2026-12-03 0505", before + "2026-12-03 0505 - Old", listOf("2026-12-03 0505 - Old")))
    }
}
