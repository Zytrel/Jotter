package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class NoteTrailTest {
    private val before = listOf("2026-12-03 0505", "2026-12-03 0505 (2) - Second", "2026-12-04 1830 - Buy milk", "Interview")

    @Test fun a_note_that_is_still_there_keeps_its_name() {
        val trail = NoteTrail()
        trail.renamed("2026-12-03 0505", "2026-12-03 0505 - Refused")   // the rename failed
        assertEquals("2026-12-03 0505", trail.find("2026-12-03 0505", before, before))
    }

    @Test fun a_renamed_note_is_followed_over_several_names() {
        val trail = NoteTrail()
        trail.renamed("Interview", "2026-12-05 0900 - Interview")
        trail.renamed("2026-12-05 0900 - Interview", "2026-12-05 0900 - Talk")
        assertEquals("2026-12-05 0900 - Talk", trail.find("Interview", before, listOf("2026-12-05 0900 - Talk")))
        assertNull(trail.find("Interview", before, listOf("2026-12-04 1830 - Buy milk")))
    }

    @Test fun a_note_renamed_before_anyone_looked_is_followed_too() {
        val trail = NoteTrail()
        trail.renamed("2026-12-03 0505", "2026-12-03 0505 - Dentist")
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
        trail.renamed("a", "b")
        trail.renamed("b", "a")
        assertNull(trail.find("a", listOf("a"), listOf("c")))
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
