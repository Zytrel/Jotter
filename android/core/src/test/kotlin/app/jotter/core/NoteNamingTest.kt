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
        assertEquals(expected, NoteNaming.recordedAt("2026-12-07 0615h (2) - Small change"))
        assertEquals(expected, NoteNaming.recordedAt("Recording 2026-12-07 06-15"))
        assertEquals(null, NoteNaming.recordedAt("Interview"))
    }

    private val t = LocalDateTime.of(2026, 12, 3, 5, 5)

    @Test fun firstRecordingOfAMinuteHasNoCounter() {
        assertEquals("2026-12-03 0505h - Scratching worsens itch", NoteNaming.build(t, 1, "Scratching worsens itch"))
        assertEquals(1, NoteNaming.nextCounter(t, emptyList()))
    }

    @Test fun secondRecordingGetsCounterTwo() {
        val existing = listOf("2026-12-03 0505h - First")
        assertEquals(2, NoteNaming.nextCounter(t, existing))
        assertEquals("2026-12-03 0505h (2) - Second", NoteNaming.build(t, 2, "Second"))
        assertEquals(3, NoteNaming.nextCounter(t, existing + "2026-12-03 0505h (2) - Second"))
    }

    @Test fun detectsNamedAndPlaceholderNames() {
        assertTrue(NoteNaming.isAlreadyNamed("2026-12-03 0505h (2) - Title"))
        assertFalse(NoteNaming.isAlreadyNamed("Recording 2026-12-03 05-05"))
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 06-15 Recording"))
        assertTrue(NoteNaming.isAlreadyNamed("2026-12-03 0505h Old title"))
    }

    @Test fun timeFromRecorderName() {
        assertEquals(LocalDateTime.of(2026, 12, 5, 15, 52), NoteNaming.timeFromFileName("Recording 2026-12-05 15-52"))
        assertNull(NoteNaming.timeFromFileName("something"))
    }

    @Test fun renameKeepsTimeAndCounter() {
        val n = NoteNaming.renamedFor("2026-12-03 0505h (2) - Old", "New", emptyList(), LocalDateTime.now())
        assertEquals("2026-12-03 0505h (2) - New", n)
    }

    @Test fun renameFromPlaceholderUsesNameTimeAndFreeCounter() {
        val n = NoteNaming.renamedFor("Recording 2026-12-03 05-05", "New", listOf("2026-12-03 0505h - Taken"), LocalDateTime.now())
        assertEquals("2026-12-03 0505h (2) - New", n)
    }

    @Test fun titleOfAndSanitize() {
        assertEquals("Title", NoteNaming.titleOf("2026-12-03 0505h (2) - Title"))
        assertEquals("a b c", NoteNaming.sanitizeTitle("a:b/c."))
        assertEquals("Note", NoteNaming.sanitizeTitle("  ."))
    }

    @Test fun heuristicAndCleanTitle() {
        assertEquals("Buy milk tomorrow", HeuristicTitle.generate("so I need to buy milk tomorrow. And more"))
        assertEquals("My title", TextTasks.cleanTitle("Title: \"My title.\""))
        assertNull(TextTasks.cleanTitle(" "))
    }

    @Test fun placeholderNameIsNotNamedAndKeepsItsTime() {
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 0615h"))
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-07 0615h (2)"))
        assertEquals(LocalDateTime.of(2026, 12, 7, 6, 15), NoteNaming.recordedAt("2026-12-07 0615h (2)"))
        assertEquals("2026-12-07 0615h (2) - New", NoteNaming.renamedFor("2026-12-07 0615h (2)", "New", emptyList(), LocalDateTime.now()))
    }

    @Test fun alwaysCounterAlsoNumbersTheFirstRecording() {
        assertEquals("2026-12-03 0505h (1)", NoteNaming.placeholderName(t, emptyList(), alwaysCounter = true))
        assertEquals("2026-12-03 0505h (2)", NoteNaming.placeholderName(t, listOf("2026-12-03 0505h (1)"), alwaysCounter = true))
        assertFalse(NoteNaming.isAlreadyNamed("2026-12-03 0505h (1)"))
    }
}
