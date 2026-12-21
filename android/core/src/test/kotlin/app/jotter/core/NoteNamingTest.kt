package app.jotter.core

import java.time.LocalDateTime
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class NoteNamingTest {
    @Test
    fun recordedAtReadsBothNameFormats() {
        val expected = java.time.LocalDateTime.of(2026, 12, 7, 6, 15)
        assertEquals(expected, NoteNaming.recordedAt("2026-12-07 0615 (2) - Small change"))
        assertEquals(expected, NoteNaming.recordedAt("Recording 2026-12-07 06-15"))
        assertEquals(null, NoteNaming.recordedAt("Interview"))
    }

    private val t = LocalDateTime.of(2026, 12, 3, 5, 5)

    @Test fun firstRecordingOfAMinuteHasNoCounter() {
        assertEquals("2026-12-03 0505 - Scratching worsens itch", NoteNaming.build(t, 1, "Scratching worsens itch"))
        assertEquals(1, NoteNaming.nextCounter(t, emptyList()))
    }

    @Test fun secondRecordingGetsCounterTwo() {
        val existing = listOf("2026-12-03 0505 - First")
        assertEquals(2, NoteNaming.nextCounter(t, existing))
        assertEquals("2026-12-03 0505 (2) - Second", NoteNaming.build(t, 2, "Second"))
        assertEquals(3, NoteNaming.nextCounter(t, existing + "2026-12-03 0505 (2) - Second"))
    }

    @Test fun detectsNamedAndPlaceholderNames() {
        assertTrue(NoteNaming.isAlreadyNamed("2026-12-03 0505 (2) - Title"))
        assertFalse(NoteNaming.isAlreadyNamed("Recording 2026-12-03 05-05"))
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 06-15 Recording"))
        assertTrue(NoteNaming.isAlreadyNamed("2026-12-03 0505 Old title"))
    }

    @Test fun timeFromRecorderName() {
        assertEquals(LocalDateTime.of(2026, 12, 5, 15, 52), NoteNaming.timeFromFileName("Recording 2026-12-05 15-52"))
        assertNull(NoteNaming.timeFromFileName("something"))
    }

    @Test fun renameKeepsTimeAndCounter() {
        val n = NoteNaming.renamedFor("2026-12-03 0505 (2) - Old", "New", emptyList(), LocalDateTime.now())
        assertEquals("2026-12-03 0505 (2) - New", n)
    }

    @Test fun renameFromPlaceholderUsesNameTimeAndFreeCounter() {
        val n = NoteNaming.renamedFor("Recording 2026-12-03 05-05", "New", listOf("2026-12-03 0505 - Taken"), LocalDateTime.now())
        assertEquals("2026-12-03 0505 (2) - New", n)
    }

    @Test fun titleOfAndSanitize() {
        assertEquals("Title", NoteNaming.titleOf("2026-12-03 0505 (2) - Title"))
        assertEquals("a b c", NoteNaming.sanitizeTitle("a:b/c."))
        assertEquals("Note", NoteNaming.sanitizeTitle("  ."))
    }

    @Test fun heuristicAndCleanTitle() {
        assertEquals("Buy milk tomorrow", HeuristicTitle.generate("so I need to buy milk tomorrow. And more"))
        assertEquals("My title", TextTasks.cleanTitle("Title: \"My title.\""))
        assertNull(TextTasks.cleanTitle(" "))
    }

    @Test fun placeholderNameIsNotNamedAndKeepsItsTime() {
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 0615"))
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 0615 (2)"))
        assertEquals(LocalDateTime.of(2026, 12, 7, 6, 15), NoteNaming.recordedAt("2026-12-07 0615 (2)"))
        assertEquals("2026-12-07 0615 (2) - New", NoteNaming.renamedFor("2026-12-07 0615 (2)", "New", emptyList(), LocalDateTime.now()))
    }

    // Until December 2026 the time in a name ended in "h" ("0505h"): such names keep working and lose the "h" with a new title.
    @Test fun namesWithTheFormerHAreStillRead() {
        assertTrue(NoteNaming.isAlreadyNamed("2026-12-03 0505h - Scratching"))
        assertTrue(NoteNaming.isAlreadyNamed("2026-12-03 0505h (2) - Scratching"))
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 0615h"))
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 0615h (2)"))
        assertEquals("Scratching", NoteNaming.titleOf("2026-12-03 0505h (2) - Scratching"))
        assertEquals(LocalDateTime.of(2026, 12, 7, 6, 15), NoteNaming.recordedAt("2026-12-07 0615h (2) - Small change"))
    }

    @Test fun aNewTitleDropsTheFormerH() {
        assertEquals(
            "2026-12-03 0505 (2) - New",
            NoteNaming.renamedFor("2026-12-03 0505h (2) - Old", "New", listOf("2026-12-03 0505h - First"), LocalDateTime.now()),
        )
        assertEquals("2026-12-07 0615 - New", NoteNaming.renamedFor("2026-12-07 0615h", "New", emptyList(), LocalDateTime.now()))
    }

    @Test fun countersOfBothFormatsAreTakenTogether() {
        assertEquals(3, NoteNaming.nextCounter(t, listOf("2026-12-03 0505h - First", "2026-12-03 0505 (2) - Second")))
        assertEquals("2026-12-03 0505 (2)", NoteNaming.placeholderName(t, listOf("2026-12-03 0505h")))
    }

    @Test fun untitledAndFormerNamesHoldTheirCounter() {
        // Same counting as the Windows app.
        assertEquals(3, NoteNaming.nextCounter(t, listOf("2026-12-03 0505", "2026-12-03 0505 (2)")))
        assertEquals(3, NoteNaming.nextCounter(t, listOf("2026-12-03 0505", "2026-12-03 0505h (2) Alter Titel")))
    }
}

class RecordingKeyTest {
    @Test fun theKeyStaysTheSameWhenATitleIsAdded() {
        assertEquals("2026-12-21 0503 1", NoteNaming.recordingKey("2026-12-21 0503"))
        assertEquals("2026-12-21 0503 1", NoteNaming.recordingKey("2026-12-21 0503 - Testaufnahme"))
        assertEquals("2026-12-21 0503 1", NoteNaming.recordingKey("2026-12-21 0503h Titel"))
        assertEquals("2026-12-21 0503 2", NoteNaming.recordingKey("2026-12-21 0503 (2) - Titel"))
    }

    @Test fun namesWithoutARecordingTimeHaveNoKey() {
        assertNull(NoteNaming.recordingKey("Recording 2026-12-05 15-52"))
        assertNull(NoteNaming.recordingKey("2026-12-21 05031 Titel"))
        assertNull(NoteNaming.recordingKey("note"))
    }
}
