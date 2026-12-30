package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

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
