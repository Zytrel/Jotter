package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertNotEquals
import kotlin.test.assertTrue

// How note ids are settled, checked and named is in testdata/shared/note-ids.json (SharedCoreTest, run by the Windows tests too).
class NoteIdsTest {
    @Test fun newIdsAreValidAndUnique() {
        val a = NoteIds.new()
        assertTrue(NoteIds.valid(a))
        assertNotEquals(a, NoteIds.new())
    }
}
