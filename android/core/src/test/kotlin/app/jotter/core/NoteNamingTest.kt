package app.jotter.core

import java.time.LocalDateTime
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

// The naming rules both apps share (named or not, counters, times, titles, recording keys) are checked by the cases in
// testdata/shared/note-naming.json (SharedCoreTest); these are the parts only the Android app has.
class NoteNamingTest {
    @Test
    fun recordedAtReadsBothNameFormats() {
        val expected = LocalDateTime.of(2026, 12, 7, 6, 15)
        assertEquals(expected, NoteNaming.recordedAt("2026-12-07 0615 (2) - Small change"))
        assertEquals(expected, NoteNaming.recordedAt("2026-12-07 0615h (2) - Small change"))
        assertEquals(expected, NoteNaming.recordedAt("2026-12-07 0615 (2)"))
        assertEquals(expected, NoteNaming.recordedAt("Recording 2026-12-07 06-15"))
        assertEquals(null, NoteNaming.recordedAt("Interview"))
    }

    private val t = LocalDateTime.of(2026, 12, 3, 5, 5)

    @Test fun placeholderNamesTakeTheNextFreeCounter() {
        assertEquals("2026-12-03 0505", NoteNaming.placeholderName(t, emptyList()))
        assertEquals("2026-12-03 0505 (2)", NoteNaming.placeholderName(t, listOf("2026-12-03 0505h")))
        assertEquals("2026-12-03 0505 (3)", NoteNaming.placeholderName(t, listOf("2026-12-03 0505", "2026-12-03 0505 (2) - Titled")))
    }

    @Test fun fixesLowercaseTitle() {
        assertEquals("Spenden Motivation Demo", TextTasks.fixCase("spenden motivation demo", "Das ist die Demo zur Spenden Motivation."))
        assertEquals("Akku vom iPhone tauschen", TextTasks.fixCase("akku vom iphone tauschen", "iPhone ist leer. Ich muss den Akku vom iPhone tauschen."))
        assertEquals("iPhone Akku tauschen", TextTasks.fixCase("iPhone Akku tauschen", "der akku"))
        assertEquals("Morgen Zahnarzt anrufen", TextTasks.fixCase("morgen zahnarzt anrufen", "Morgen muss ich den Zahnarzt anrufen. Ich rufe morgen an."))
        assertEquals("Spenden demo", TextTasks.fixCase("spenden demo", "spenden demo ohne jede großschreibung"))
    }

    @Test fun heuristicAndCleanTitle() {
        assertEquals("Buy milk tomorrow", HeuristicTitle.generate("so I need to buy milk tomorrow. And more"))
        assertEquals("My title", TextTasks.cleanTitle("Title: \"My title.\""))
        assertNull(TextTasks.cleanTitle(" "))
    }
}
