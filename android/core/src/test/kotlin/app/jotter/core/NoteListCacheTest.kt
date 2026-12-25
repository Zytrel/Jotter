package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class NoteListCacheTest {
    private val folder = "content://com.android.externalstorage.documents/tree/primary%3AJotter"
    private val notes = listOf(
        CachedNote("2026-12-24 1404 - Shopping list", "m4a", 1_766_000_000_000, true, 12_345, 98_765),
        CachedNote("Recording 7", "wav", 1_765_000_000_000, false),
        CachedNote("2026-12-23 0901 - Tabs\tin a title", "m4a", 5, true, 0, 0),
    )

    @Test
    fun `a list comes back as it was written`() {
        assertEquals(notes, NoteListCache.decode(NoteListCache.encode(folder, notes), folder))
    }

    @Test
    fun `an empty folder is an empty list, not a missing one`() {
        assertEquals(emptyList(), NoteListCache.decode(NoteListCache.encode(folder, emptyList()), folder))
    }

    @Test
    fun `the list of another folder is not shown`() {
        assertNull(NoteListCache.decode(NoteListCache.encode(folder, notes), "${folder}2"))
    }

    @Test
    fun `no file, an empty file and another format give nothing`() {
        assertNull(NoteListCache.decode(null, folder))
        assertNull(NoteListCache.decode("", folder))
        assertNull(NoteListCache.decode("""[{"key":"a","title":"a","at":1}]""", folder))
        assertNull(NoteListCache.decode(NoteListCache.encode(folder, notes).replaceFirst("jotter-list 1", "jotter-list 2"), folder))
    }

    @Test
    fun `a file that was cut off gives nothing`() {
        val text = NoteListCache.encode(folder, notes)
        assertNull(NoteListCache.decode(text.dropLast(10), folder))
        assertNull(NoteListCache.decode(text.dropLast(1), folder))
    }

    @Test
    fun `a damaged line loses only its own recording`() {
        val lines = NoteListCache.encode(folder, notes).split('\n').toMutableList()
        lines[3] = "not\ta\tline"
        assertEquals(listOf(notes[0], notes[2]), NoteListCache.decode(lines.joinToString("\n"), folder))
        lines[3] = "x\t-1\t-1\t0\twav\tRecording 7"
        assertEquals(listOf(notes[0], notes[2]), NoteListCache.decode(lines.joinToString("\n"), folder))
    }

    @Test
    fun `a name is never there twice`() {
        val twice = NoteListCache.encode(folder, listOf(notes[0], notes[1], notes[0].copy(modifiedAt = 1)))
        assertEquals(listOf(notes[0], notes[1]), NoteListCache.decode(twice, folder))
    }

    @Test
    fun `a name with a line break is left out`() {
        val odd = CachedNote("two\nlines", "m4a", 1, false)
        assertEquals(listOf(notes[1]), NoteListCache.decode(NoteListCache.encode(folder, listOf(odd, notes[1])), folder))
    }
}
