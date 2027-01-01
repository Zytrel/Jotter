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
    private var fullSync = false
    private val store = NoteStore(dir, { deleteAfterSync }, { keepDays }, { 5_000L }, { now }, { fullSync })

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
    fun aRefusedRecordingMoveIsNotReportedAsQueued() {
        assertFalse(store.commit("missing", store.newRecordingFile("missing"), 1000))
        assertFalse(File(dir, "missing.json").exists())
        val recording = store.newRecordingFile("a").apply { writeText("audio") }
        assertTrue(File(dir, "a.m4a").mkdir())
        assertFalse(store.commit("a", recording, 1000))
        assertEquals("audio", recording.readText())
        assertFalse(File(dir, "a.json").exists())
    }

    @Test
    fun aFinishedRecordingThatCouldNotBeQueuedIsQueuedLater() {
        val recording = store.newRecordingFile("a").apply { writeText("audio"); setLastModified(now) }
        val blocked = File(dir, "a.json.tmp").apply { mkdir() }
        assertTrue(runCatching { store.commit("a", recording, 1000) }.isFailure)
        store.tidy()
        assertTrue(store.pending().isEmpty())   // the recorder may be queueing it right now
        assertTrue(blocked.delete())
        now += 2 * 60_000L
        store.tidy()
        val note = store.pending().single()
        assertEquals("audio", note.audio.readText())
        assertEquals(now - 2 * 60_000L - 5_000L, java.time.OffsetDateTime.parse(note.header.startedAt).toInstant().toEpochMilli())
        assertFalse(recording.exists())
    }

    @Test
    fun aRepeatedIdCannotReplaceAQueuedRecording() {
        record("a")
        val second = store.newRecordingFile("a").apply { writeText("other") }
        assertFalse(store.commit("a", second, 2000))
        assertEquals("other", second.readText())
        val first = store.pending().single()
        assertEquals("audio", first.audio.readText())
        assertEquals(1000L, first.header.durationMs)
    }

    @Test
    fun aFailedConfirmationWriteKeepsTheRecordingQueuedUntilTheNextAck() {
        record("a")
        val blocked = File(dir, "a.sent.tmp").apply { mkdir() }
        store.acknowledge("a")
        assertEquals("a", store.pending().single().header.id)
        assertTrue(blocked.delete())
        store.acknowledge("a")
        assertTrue(store.notes.value.single().sent)
    }

    @Test
    fun anUnwritableErasureKeepsTheWatchCopy() {
        fullSync = true
        record("a")
        store.acknowledge("a")
        assertTrue(File(dir, "a.gone.tmp").mkdir())
        assertFalse(store.delete("a"))
        assertTrue(store.notes.value.single().hasAudio)
        assertTrue(File(dir, "a.m4a").isFile)
    }

    @Test
    fun aClockCorrectionDoesNotBlockResending() {
        record("a")
        store.markSent(store.pending().single())
        val note = store.pending().single()
        assertTrue(note.waitingForAck(now))
        assertFalse(note.waitingForAck(now + 120_000L))
        assertFalse(note.waitingForAck(now - 3600_000L))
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

    // --- "Full sync" ---

    private val listed = TextUpdate("p-1", "Shopping", "Milk", "2026-12-20T09:02:00+01:00", 4_000)

    @Test
    fun onlyADeletionByHandWithFullSyncIsToldToThePhone() {
        record("a")
        store.acknowledge("a")
        store.delete("a")
        assertTrue(store.erasures().isEmpty())   // the option is off
        fullSync = true
        record("b")
        store.acknowledge("b")
        assertTrue(store.mirrors)
        store.delete("b")
        assertEquals(listOf("b"), store.erasures().map { it.id })
        assertTrue(store.awaitsErase("b"))
        assertEquals(Offer.LATER, store.answerOffer("b"))   // not "gone": the phone would forget which file it is
        assertFalse(store.setText(TextUpdate("b", "T", "x", "2026-12-20T09:02:00+01:00", 1)))   // and it does not come back
        store.erased("b")
        assertTrue(dir.list()!!.isEmpty())
    }

    @Test
    fun fullSyncDoesNotApplyWithDeleteAfterSync() {
        fullSync = true
        deleteAfterSync = true
        assertFalse(store.mirrors)
        record("a")
        store.delete("a")
        assertTrue(store.erasures().isEmpty())
        assertFalse(store.setText(listed))
    }

    @Test
    fun whatThePhoneDeletedOrTheClockClearedIsNotToldBack() {
        fullSync = true
        keepDays = 1
        record("a")
        record("b")
        store.acknowledge("a")
        store.acknowledge("b")
        assertTrue(store.deletedOnPhone("a"))
        days(2)
        store.tidy()
        assertTrue(store.erasures().isEmpty())
    }

    @Test
    fun aDeletionThePhoneNeverAnswersIsGivenUp() {
        fullSync = true
        record("a")
        store.acknowledge("a")
        store.delete("a")
        days(29)
        store.tidy()
        assertEquals(1, store.erasures().size)
        days(2)
        store.tidy()
        assertTrue(store.erasures().isEmpty())
    }

    @Test
    fun aRecordingOfThePhoneIsListedWithoutAudioOnlyWithFullSync() {
        assertFalse(store.setText(listed))
        assertTrue(ids().isEmpty())
        fullSync = true
        assertFalse(store.setText(TextUpdate("p-1", "Shopping", "Milk")))   // the phone did not say when it was made
        assertTrue(store.setText(listed))
        val note = store.notes.value.single()
        assertEquals("Shopping", note.title)
        assertEquals(4_000L, note.durationMs)
        assertTrue(note.sent)
        assertFalse(note.hasAudio)
        assertEquals("Milk", store.transcript("p-1"))
        assertEquals(Offer.DROPPED, store.answerOffer("p-1"))
        // A new name carries another time.
        assertTrue(store.setText(listed.copy(startedAt = "2026-12-21T10:00:00+01:00", durationMs = 5_000)))
        assertEquals(5_000L, store.notes.value.single().durationMs)
    }

    @Test
    fun theAudioComesWhenItIsPlayedAndGoesAgainWhenItsTimeIsUp() {
        fullSync = true
        keepDays = 7
        store.setText(listed)
        store.hold("p-1")   // open in the player, which asks the phone
        assertTrue(replace("p-1", "fetched"))
        assertTrue(store.notes.value.single().hasAudio)
        store.release("p-1")
        days(6)
        store.tidy()
        assertTrue(store.notes.value.single().hasAudio)
        days(2)
        store.tidy()
        // Only the audio: the recording stays in the list, and the phone is not told anything.
        assertFalse(store.notes.value.single().hasAudio)
        assertEquals("Shopping", store.notes.value.single().title)
        assertTrue(store.erasures().isEmpty())
    }

    @Test
    fun aRecordingMadeHereKeepsItsPlaceWhenItsAudioIsClearedAway() {
        fullSync = true
        keepDays = 1
        record("sent")
        store.acknowledge("sent")
        record("waiting")
        days(3)
        store.tidy()
        assertEquals(listOf(true, false), store.notes.value.sortedBy { it.id }.map { it.sent })
        assertFalse(store.notes.value.first { it.id == "sent" }.hasAudio)
        assertTrue(store.notes.value.first { it.id == "waiting" }.hasAudio)   // never sent: never touched
    }

    @Test
    fun openingARecordingRestartsItsTime() {
        fullSync = true
        keepDays = 7
        record("a")
        store.acknowledge("a")
        days(6)
        store.hold("a")
        store.release("a")
        days(6)
        store.tidy()
        assertTrue(store.notes.value.single().hasAudio)
    }

    @Test
    fun switchingFullSyncOffKeepsWhatHasAudioUnlessTheUserWantsItGone() {
        fullSync = true
        store.setText(listed)
        record("kept")
        store.acknowledge("kept")
        record("waiting")
        fullSync = false
        store.tidy()
        assertEquals(setOf("kept", "waiting"), ids().toSet())   // what was listed without audio has left the list
        store.removeSent()
        assertEquals(listOf("waiting"), ids())
        assertTrue(store.erasures().isEmpty())   // here only: the phone keeps everything
    }

    @Test
    fun thePhoneIsToldTheModeOnlyWhenItDoesNotKnowIt() {
        assertEquals(null, PhoneErase.modeToTell(mirrors = false, told = ""))   // never on: nothing to say
        assertEquals("1", PhoneErase.modeToTell(mirrors = true, told = ""))
        assertEquals(null, PhoneErase.modeToTell(mirrors = true, told = "1"))
        assertEquals("0", PhoneErase.modeToTell(mirrors = false, told = "1"))
        assertEquals("1", PhoneErase.modeToTell(mirrors = true, told = "0"))
    }

    @Test
    fun aTextMessageMaySayWhenTheRecordingWasMade() {
        val line = """{"v":1,"id":"ab-1","title":"T","text":"x","startedAt":"2026-12-20T09:02:00+01:00","durationMs":4000}"""
        assertEquals(TextUpdate("ab-1", "T", "x", "2026-12-20T09:02:00+01:00", 4_000), TextUpdate.parse(line))
        assertEquals(null, TextUpdate.parse(line.replace("2026-12-20T09:02:00+01:00", "soon"))?.startedAt)
    }

    @Test
    fun aStarredRecordingCannotBeDeletedHere() {
        fullSync = true
        record("a")
        store.acknowledge("a")
        assertTrue(store.setText(TextUpdate("a", "Keep", "", starred = true)))
        assertTrue(store.notes.value.single().starred)
        assertFalse(store.delete("a"))
        assertEquals(listOf("a"), ids())
        assertTrue(store.erasures().isEmpty())
        // The star was taken away in the phone app.
        assertTrue(store.setText(TextUpdate("a", "Keep", "")))
        assertFalse(store.notes.value.single().starred)
        assertTrue(store.delete("a"))
        assertEquals(listOf("a"), store.erasures().map { it.id })
    }

    @Test
    fun aTextMessageMaySayThatTheRecordingIsStarred() {
        assertTrue(TextUpdate.parse("""{"v":1,"id":"ab-1","title":"T","text":"x","star":true}""")!!.starred)
        assertFalse(TextUpdate.parse("""{"v":1,"id":"ab-1","title":"T","text":"x"}""")!!.starred)
    }

    @Test
    fun anAppThatStartsAgainReadsTheSameListFromTheFiles() {
        fullSync = true
        keepDays = 7
        record("a")
        store.acknowledge("a")
        assertTrue(store.setText(TextUpdate("b", "From the phone", "", "2026-12-20T09:02:00+01:00", 4_000)))
        days(3)
        store.hold("a")
        store.release("a")
        val again = NoteStore(dir, { deleteAfterSync }, { keepDays }, { 5_000L }, { now }, { fullSync })
        again.tidy()
        assertEquals(store.notes.value, again.notes.value)
        // Opened three days in: its time is up seven days after that, for the one that starts again too.
        days(5)
        again.tidy()
        assertTrue(again.notes.value.single { it.id == "a" }.hasAudio)
        days(2)
        again.tidy()
        assertEquals(listOf(false, false), again.notes.value.map { it.hasAudio })
    }

    @Test
    fun aSidecarThatCannotBeReadIsLeftAloneAndReadAgainLater() {
        keepDays = 7
        record("a")
        store.acknowledge("a")
        val sidecar = File(dir, "a.sent")
        val good = sidecar.readText()
        sidecar.writeText("{")   // cut short by something outside the app
        val again = NoteStore(dir, { deleteAfterSync }, { keepDays }, { 5_000L }, { now }, { fullSync })
        days(8)
        again.tidy()
        assertTrue(again.notes.value.isEmpty())
        assertEquals(setOf("a.m4a", "a.sent"), dir.list()!!.toSet())
        sidecar.writeText(good)
        again.refresh()
        assertEquals(listOf("a"), again.notes.value.map { it.id })
        again.tidy()
        assertTrue(dir.list()!!.isEmpty())
    }

    @Test
    fun whatThePhoneCorrectsAboutARecordingWithoutAudioShowsInTheList() {
        fullSync = true
        assertTrue(store.setText(TextUpdate("b", "T", "", "2026-12-20T09:02:00+01:00", 4_000)))
        assertEquals(4_000L, store.notes.value.single().durationMs)
        assertTrue(store.setText(TextUpdate("b", "T", "", "2026-12-20T09:03:00+01:00", 6_000)))
        val note = store.notes.value.single()
        assertEquals(6_000L, note.durationMs)
        assertEquals(3, note.startedAt.minute)
    }
}
