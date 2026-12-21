package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotEquals
import kotlin.test.assertTrue

class NoteIdsTest {
    private fun f(id: String, name: String, minute: Long = 0, note: String = "") = NoteIds.Item(id, name, 1_000_000 + minute * 60_000, note)
    private fun counter(): () -> String { var n = 0; return { "new" + ++n } }

    @Test fun filesWithoutAnIdArePairedByTodaysNames() {
        val c = NoteIds.settle(listOf(f("a", "2026-12-21 0503 - A.m4a"), f("b", "2026-12-21 0503 - A.txt"), f("c", "2026-12-21 0504.m4a")), counter())
        assertEquals(3, c.size)
        assertEquals(c["a"], c["b"])
        assertNotEquals(c["a"], c["c"])
    }

    @Test fun aFileWithoutAnIdJoinsTheNoteOfTheSameName() =
        assertEquals(mapOf("b" to "N1"), NoteIds.settle(listOf(f("a", "x.m4a", note = "N1"), f("b", "X.txt")), counter()))

    @Test fun settledFilesGiveNoChanges() =
        assertEquals(emptyMap(), NoteIds.settle(listOf(f("a", "x.m4a", note = "N1"), f("b", "y.txt", note = "N1"), f("c", "z.txt", note = "N2")), counter()))

    @Test fun aCopyBecomesANoteOfItsOwnAndTakesItsTranscriptAlong() {
        val c = NoteIds.settle(listOf(
            f("a", "x.m4a", 0, "N1"), f("b", "x.txt", 0, "N1"),
            f("c", "Copy of x.m4a", 5, "N1"), f("d", "Copy of x.txt", 5, "N1")), counter())
        assertEquals(mapOf("c" to "new1", "d" to "new1"), c)
    }

    @Test fun aSecondTranscriptOfANoteBecomesItsOwnNote() =
        assertEquals(mapOf("c" to "new1"), NoteIds.settle(listOf(f("a", "x.m4a", 0, "N1"), f("b", "x.txt", 1, "N1"), f("c", "old.txt", 0, "N1")), counter()))

    @Test fun aLoneTranscriptNamedLikeALoneRecordingTakesItsId() =
        // Two devices gave the pair ids at the same time, each wrote one of them.
        assertEquals(mapOf("b" to "N1"), NoteIds.settle(listOf(f("a", "x.m4a", note = "N1"), f("b", "x.txt", note = "N2")), counter()))

    @Test fun aTranscriptOnlyNoteKeepsItsId() =
        assertEquals(emptyMap(), NoteIds.settle(listOf(f("a", "x.m4a", note = "N1"), f("b", "x.txt", note = "N1"), f("c", "lonely.txt", note = "N2")), counter()))

    @Test fun anInvalidIdFromDriveIsReplaced() {
        for (bad in listOf("a b", "<script>", "x".repeat(65)))
            assertEquals(mapOf("a" to "new1"), NoteIds.settle(listOf(f("a", "x.m4a", note = bad)), counter()))
    }

    @Test fun newIdsAreValidAndUnique() {
        val a = NoteIds.new()
        assertTrue(NoteIds.valid(a))
        assertNotEquals(a, NoteIds.new())
    }
}
