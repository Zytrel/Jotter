package app.jotter.wear

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.nio.file.Files

/** What stays on the watch, and for how long. */
class NoteListTest {
    private val dir: File = Files.createTempDirectory("notes").toFile()
    private var deleteAfterSync = false
    private var keepDays = 0
    private var now = 1_800_000_000_000L
    private val store = NoteStore(dir, { deleteAfterSync }, { keepDays }, { 5_000L }, { now })

    @After
    fun cleanUp() {
        dir.deleteRecursively()
    }

    private fun record(id: String) {
        val file = store.newRecordingFile(id).apply { writeText("audio") }
        store.commit(id, file, 1_000)
    }

    private fun ids() = store.notes.value.map { it.id }

    private fun days(n: Int) {
        now += n * 24 * 60 * 60 * 1000L
    }

    @Test
    fun aConfirmedNoteStaysAsSentWhenDeleteAfterSyncIsOff() {
        record("a")
        assertFalse(store.notes.value.single().sent)
        store.acknowledge("a")
        assertTrue(store.notes.value.single().sent)
        assertEquals(1_000L, store.notes.value.single().durationMs)
        assertEquals(0, store.pendingCount.value)
        assertTrue(store.pending().isEmpty())
    }

    @Test
    fun aConfirmedNoteGoesWhenDeleteAfterSyncIsOn() {
        deleteAfterSync = true
        record("a")
        store.acknowledge("a")
        assertTrue(ids().isEmpty())
        assertTrue(dir.list()!!.isEmpty())
    }

    @Test
    fun waitingNotesComeFirst() {
        record("a")
        store.acknowledge("a")
        record("b")
        assertEquals(listOf("b", "a"), ids())
    }

    @Test
    fun sentNotesGoWhenTheirTimeIsUpButWaitingOnesNever() {
        keepDays = 7
        record("sent")
        store.acknowledge("sent")
        record("waiting")
        days(6)
        store.tidy()
        assertEquals(listOf("waiting", "sent"), ids())
        days(1)
        store.tidy()
        assertEquals(listOf("waiting"), ids())
        days(1000)
        store.tidy()
        assertEquals(listOf("waiting"), ids())
    }

    @Test
    fun neverKeepsSentNotesAndTheLimitDoesNotApplyWithDeleteAfterSyncOn() {
        record("a")
        store.acknowledge("a")
        days(1000)
        store.tidy()
        assertEquals(listOf("a"), ids())
        keepDays = 1
        deleteAfterSync = true
        store.tidy()
        assertEquals(listOf("a"), ids())
    }

    @Test
    fun aSecondConfirmationDoesNotRestartTheTimeLimit() {
        keepDays = 7
        record("a")
        store.acknowledge("a")
        days(5)
        store.acknowledge("a")
        days(2)
        store.tidy()
        assertTrue(ids().isEmpty())
    }

    @Test
    fun anOpenNoteIsClearedAwayOnlyAfterItIsClosed() {
        deleteAfterSync = true
        record("a")
        store.hold("a")
        store.acknowledge("a")
        store.tidy()
        assertTrue(store.notes.value.single().sent)
        assertTrue(File(dir, "a.m4a").exists())
        store.release("a")
        assertTrue(dir.list()!!.isEmpty())
    }

    @Test
    fun aNoteThatIsBeingSentCannotBeDeleted() {
        record("a")
        val note = store.pending().single()
        assertTrue(store.beginSend(note))
        assertFalse(store.delete("a"))
        store.endSend()
        assertTrue(store.delete("a"))
        assertFalse(store.beginSend(note))   // the pass that still has it on its list skips it
        assertTrue(dir.list()!!.isEmpty())
        store.acknowledge("a")
        assertTrue(ids().isEmpty())
    }

    @Test
    fun copiesKeptByEarlierVersionsAreListedAsSent() {
        keepDays = 7
        File(dir, "old.m4a").apply { writeText("audio"); setLastModified(now - 100L * 24 * 60 * 60 * 1000) }
        store.tidy()
        val note = store.notes.value.single()
        assertTrue(note.sent)
        assertEquals(5_000L, note.durationMs)
        assertEquals(File(dir, "old.m4a").lastModified() - 5_000L, note.startedAt.toInstant().toEpochMilli())
        days(7)
        store.tidy()
        assertTrue(ids().isEmpty())
    }
}
