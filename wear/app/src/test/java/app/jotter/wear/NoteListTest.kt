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
    fun theNewestComesFirst() {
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

    private fun replacement(id: String, audio: String, claimed: String = audio): Replacement {
        val sha = java.security.MessageDigest.getInstance("SHA-256").digest(claimed.toByteArray()).joinToString("") { "%02x".format(it) }
        return Replacement(id, audio.length.toLong(), sha, 700)
    }

    private fun replace(id: String, audio: String, claimed: String = audio) =
        store.replace(replacement(id, audio, claimed), audio.byteInputStream())

    @Test
    fun anEditedVersionReplacesTheKeptCopy() {
        record("a")
        store.acknowledge("a")
        assertEquals(Offer.WANT, store.answerOffer("a"))
        assertTrue(replace("a", "edited"))
        assertEquals("edited", File(dir, "a.m4a").readText())
        assertEquals(700L, store.notes.value.single().durationMs)
        assertTrue(store.notes.value.single().sent)
    }

    @Test
    fun aBrokenTransferLeavesTheOldRecording() {
        record("a")
        store.acknowledge("a")
        assertFalse(replace("a", "edit", claimed = "edited"))
        assertEquals("audio", File(dir, "a.m4a").readText())
        assertEquals(setOf("a.m4a", "a.sent"), dir.list()!!.toSet())
    }

    @Test
    fun queuedOpenAndDeletedNotesAreNotReplaced() {
        record("a")
        assertEquals(Offer.LATER, store.answerOffer("a"))
        assertFalse(replace("a", "edited"))
        store.acknowledge("a")
        store.hold("a")
        assertEquals(Offer.LATER, store.answerOffer("a"))
        assertFalse(replace("a", "edited"))
        store.release("a")
        store.delete("a")
        assertEquals(Offer.GONE, store.answerOffer("a"))
        assertFalse(replace("a", "edited"))
        assertTrue(dir.list()!!.isEmpty())
    }

    @Test
    fun theHeaderOfAnEditedRecordingIsChecked() {
        val line = """{"v":1,"id":"ab-1","size":3,"sha256":"00","durationMs":5}""" + "\nabc"
        assertEquals(Replacement("ab-1", 3, "00", 5), Replacement.read(line.byteInputStream()))
        assertEquals(null, Replacement.read(line.replace("\"v\":1", "\"v\":2").byteInputStream()))
        assertEquals(null, Replacement.read(line.replace("ab-1", "../x").byteInputStream()))
    }

    @Test
    fun titleAndTranscriptStayWithTheRecording() {
        record("a")
        store.acknowledge("a")
        assertTrue(store.setText(TextUpdate("a", "Dentist", "Call them")))
        assertEquals("Dentist", store.notes.value.single().title)
        assertTrue(store.notes.value.single().hasTranscript)
        assertEquals("Call them", store.transcript("a"))
        // A later title without a text takes the transcript away again.
        assertTrue(store.setText(TextUpdate("a", "Dentist at nine", "")))
        assertEquals("Dentist at nine" to false, store.notes.value.single().let { it.title to it.hasTranscript })
        store.delete("a")
        assertTrue(dir.list()!!.isEmpty())
        assertFalse(store.setText(TextUpdate("a", "Dentist", "Call them")))
        assertTrue(dir.list()!!.isEmpty())
    }

    @Test
    fun aTextSentBeforeTheConfirmationGoesWithTheRecording() {
        deleteAfterSync = true
        record("a")
        assertTrue(store.setText(TextUpdate("a", "Dentist", "Call them")))
        store.acknowledge("a")
        assertTrue(dir.list()!!.isEmpty())
    }

    @Test
    fun aLengthThePhoneCouldNotReadKeepsTheKnownOne() {
        record("a")
        store.acknowledge("a")
        val before = store.notes.value.single().durationMs
        val sha = java.security.MessageDigest.getInstance("SHA-256").digest("edited".toByteArray()).joinToString("") { "%02x".format(it) }
        assertTrue(store.replace(Replacement("a", 6, sha, 0), "edited".byteInputStream()))
        assertEquals(before, store.notes.value.single().durationMs)
    }

    @Test
    fun aTextMessageIsChecked() {
        assertEquals(TextUpdate("ab-1", "T", "x"), TextUpdate.parse("""{"v":1,"id":"ab-1","title":"T","text":"x"}"""))
        assertEquals(null, TextUpdate.parse("""{"v":2,"id":"ab-1","title":"T","text":"x"}"""))
        assertEquals(null, TextUpdate.parse("""{"v":1,"id":"../x","title":"T","text":"x"}"""))
    }

    @Test
    fun thePhoneIsNotAskedAgainWithinAMinute() {
        assertTrue(PhoneCheck.wanted(askedAt = 0, time = 1_000_000))
        assertFalse(PhoneCheck.wanted(askedAt = 1_000_000, time = 1_030_000))
        assertTrue(PhoneCheck.wanted(askedAt = 1_000_000, time = 1_060_000))
        assertTrue(PhoneCheck.wanted(askedAt = 1_000_000, time = 900_000))   // the clock was set back
    }

    @Test
    fun aRecordingDeletedOnThePhoneGoesHereToo() {
        record("a")
        record("b")
        store.acknowledge("a")
        store.acknowledge("b")
        store.setText(TextUpdate("a", "Title", "Text"))
        assertTrue(store.deletedOnPhone("a"))
        assertEquals(listOf("b"), ids())
        assertTrue(dir.list()!!.none { it.startsWith("a.") })
        assertTrue(store.deletedOnPhone("a"))         // told again: still gone
        assertTrue(store.deletedOnPhone("unknown"))
        assertEquals(listOf("b"), ids())
    }

    @Test
    fun aRecordingThatWaitsToBeSentIsNeverDeletedByThePhone() {
        record("a")
        assertFalse(store.deletedOnPhone("a"))
        assertEquals(listOf("a"), ids())
        assertTrue(File(dir, "a.m4a").exists())
    }

    @Test
    fun aRecordingDeletedOnThePhoneWhileOpenGoesWhenThePlayerCloses() {
        record("a")
        store.acknowledge("a")
        store.hold("a")
        assertTrue(store.deletedOnPhone("a"))
        assertTrue(File(dir, "a.m4a").exists())
        store.release("a")
        assertTrue(dir.list()!!.isEmpty())
    }
}
