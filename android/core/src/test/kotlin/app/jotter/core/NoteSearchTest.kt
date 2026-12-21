package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** Same cases as NoteSearchTests in the Windows app. */
class NoteSearchTest {
    private val name = "2026-12-07 0615h - Kleingeld für Münzmaschinen"

    @Test fun emptyQueryMatchesEverything() {
        assertTrue(NoteSearch.terms("   ").isEmpty())
        assertTrue(NoteSearch.matches(name, NoteSearch.terms("")))
    }

    @Test fun findsNamePartsWhateverTheCaseAndAccents() {
        for (q in listOf("kleingeld", "MÜNZ", "munz", "2026-12-07", "0615h")) assertTrue(NoteSearch.matches(name, NoteSearch.terms(q)), q)
    }

    @Test fun findsTranscriptTextAndReadsItOnlyWhenNeeded() {
        var reads = 0
        val text = { reads++; "Noch Euro-Münzen für den Automaten holen." }
        assertTrue(NoteSearch.matches(name, NoteSearch.terms("kleingeld"), text))
        assertEquals(0, reads)
        assertTrue(NoteSearch.matches(name, NoteSearch.terms("automaten"), text))
        assertEquals(1, reads)
    }

    @Test fun everyWordMustMatchInNameOrTranscript() {
        val terms = NoteSearch.terms("kleingeld  automaten")
        assertTrue(NoteSearch.matches(name, terms) { "zum Automaten" })
        assertFalse(NoteSearch.matches(name, terms) { "zur Bank" })
        assertFalse(NoteSearch.matches(name, terms))
    }
}
