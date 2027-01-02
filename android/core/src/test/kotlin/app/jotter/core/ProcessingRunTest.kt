package app.jotter.core

import kotlinx.coroutines.runBlocking
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** What a run does in the open app and in the background worker: what is the same for both, and what is meant to differ. */
class ProcessingRunTest {
    private fun app(phone: FakePhone) = runBlocking { phone.openApp() }
    private fun worker(phone: FakePhone) = runBlocking { phone.onScreen = false; phone.backgroundWorker() }

    private fun cloud(name: String) = FakeNote(name)
    private fun phone(name: String, early: Boolean = false) = FakeNote(name, route = SpeechRoute.Phone, early = early)
    private fun done(name: String) = FakeNote(name, hasTranscript = true)

    private fun FakePhone.steps() = log.filter { it != "ended" && it != "service works" }

    // --- the same for both ---

    @Test fun aNewRecordingGoesToDriveFinished() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A"))
            run(phone)
            assertEquals(listOf("transcribe A", "service works", "A is now A - Title", "ended", "sync"), phone.log)
        }
    }

    @Test fun aRecordingFinishedByAnotherDeviceIsNotTranscribedAgain() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A")).apply { onDrive += "A.m4a"; finishedElsewhere += "A" }
            run(phone)
            assertEquals(listOf("sync"), phone.log)
            assertEquals(listOf("A - Elsewhere"), phone.folder.map { it.baseName })
        }
    }

    /** The look at Drive is a whole sync: before the new recording is transcribed it would send that up as it was recorded. */
    @Test fun aTitleThatIsOwedWaitsForTheNewRecordings() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(done("A - First words"), cloud("B")).apply { owed += "A - First words.m4a"; onDrive += "A - First words.m4a" }
            run(phone)
            assertEquals(listOf("transcribe B", "B is now B - Title", "sync", "name A - First words", "A - First words is now A - Title", "sync"), phone.steps())
        }
    }

    @Test fun aTranscriptReplacedBeforeTheTitleSyncUsesTheCurrentDocument() {
        for (run in listOf(::app, ::worker)) {
            val old = done("A - First words")
            val fresh = old.copy()
            val phone = FakePhone(old, cloud("B")).apply {
                owed += old.fileName
                onDrive += old.fileName
                meanwhile["B"] = { folder[0] = fresh }
                title = { if (it.fileName == old.fileName) assertTrue(it === fresh); Heard.Title }
            }
            run(phone)
            assertTrue("name A - First words" in phone.log)
        }
    }

    @Test fun aFailedTranscriptionAfterLookingAtDriveDoesNotSyncAgain() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A")).apply { onDrive += "A.m4a"; heard["A"] = Heard.Busy }
            val result = run(phone)
            assertFalse(result.worked)
            assertEquals(1, phone.log.count { it == "sync" })
            assertTrue("transcribe A" in phone.log)
        }
    }

    @Test fun aRecordingThatCannotBeTranscribedNowIsNoReasonToLookAtDrive() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(FakeNote("A", route = SpeechRoute.Wait), cloud("B")).apply { onDrive += "A.m4a" }
            run(phone)
            assertEquals(listOf("transcribe B", "B is now B - Title", "sync"), phone.steps())
        }
    }

    @Test fun whatTheLookAtDriveBringsGetsTheNextRun() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A")).apply { onDrive += "A.m4a"; brings += cloud("B") }
            run(phone)
            assertEquals(listOf("sync", "transcribe A", "A is now A - Title", "run again", "sync"), phone.steps())
            assertFalse(phone.folder.single { it.baseName == "B" }.hasTranscript)
            // Also when it only was about a title.
            val titles = FakePhone(done("A - First words")).apply { owed += "A - First words.m4a"; onDrive += "A - First words.m4a"; brings += cloud("B") }
            run(titles)
            assertTrue("run again" in titles.log)
        }
    }

    @Test fun anOutageEndsTheRunAndTheRestWaitsForTheRetry() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A"), cloud("B"), cloud("C")).apply { heard += listOf("A", "B", "C").associateWith { Heard.Offline } }
            run(phone)
            assertEquals(listOf("transcribe A", "failed A", "transcribe B", "failed B", "retry: Offline", "sync, unfinished: A, B, C"), phone.steps())
        }
    }

    @Test fun aRefusedRecordingIsNotRetried() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A"), cloud("B")).apply { heard["A"] = Heard.Rejected }
            run(phone)
            assertEquals(listOf("transcribe A", "failed A", "transcribe B", "B is now B - Title", "sync, unfinished: A"), phone.steps())
        }
    }

    @Test fun oneTriedJustNowIsNotAskedForItsTitleTwice() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A")).apply { title = { Heard.Rejected } }
            run(phone)
            assertEquals(listOf("transcribe A", "A is now A - First words", "sync"), phone.steps())
            assertEquals(setOf("A - First words.m4a"), phone.owed)
        }
    }

    @Test fun withoutTheTitleServiceTheOthersAreNotAskedFor() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(done("A - First words"), done("B - First words")).apply { owed += folder.map { it.fileName }; title = { Heard.Busy } }
            run(phone)
            assertEquals(listOf("name A - First words", "retry: Busy", "sync"), phone.steps())
        }
    }

    @Test fun whatIsSilentLeftOutOrDoneIsNotSent() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A"), cloud("B"), done("C - Title"), cloud("D - Title")).apply { silent += "A"; leave += "B" }
            run(phone)
            assertEquals(listOf("transcribe D - Title", "sync, unfinished: A, B"), phone.steps())   // D keeps its title
        }
    }

    @Test fun aTitledRecordingWithoutSpeechStays() {
        for (run in listOf(::app, ::worker)) {
            val phone = FakePhone(cloud("A"), cloud("B - Title")).apply { heard["A"] = Heard.NoSpeech; heard["B - Title"] = Heard.NoSpeech }
            run(phone)
            assertEquals(listOf("B - Title"), phone.folder.map { it.baseName })
            assertEquals(setOf("B - Title"), phone.silent)
        }
    }

    @Test fun aRecordingThatComesInMeanwhileBelongsToTheNextRun() {
        val phone = FakePhone(cloud("A")).apply { meanwhile["A"] = { folder += cloud("B") } }
        app(phone)
        assertEquals(listOf("transcribe A", "A is now A - Title", "run again", "sync, unfinished: B"), phone.steps())
    }

    @Test fun aFolderThatCannotBeReadEndsTheRun() = runBlocking<Unit> {
        val phone = FakePhone(cloud("A")).apply { onDrive += "A.m4a"; read(); folderFails = true }
        assertFalse(phone.byHand().run())
        assertEquals(listOf("sync"), phone.log)
    }

    // --- only in the open app ---

    @Test fun theAudioComesBeforeTheTranscript() {
        val phone = FakePhone(phone("A"), cloud("B")).apply { unedited += listOf("A", "B") }
        app(phone)
        assertEquals(listOf("edit A", "edit B", "transcribe A on the phone", "A is now A - Title", "transcribe B", "B is now B - Title", "sync"), phone.steps())
    }

    /** Left before the run began: the service does not wait for the audio edits, the phone does. */
    @Test fun offScreenTheAppSendsUneditedAudioOnlyToTheService() {
        val phone = FakePhone(phone("A", early = true), cloud("B")).apply { unedited += listOf("A", "B"); onScreen = false; cloudTitles = false }
        app(phone)
        assertEquals(listOf("transcribe B", "B is now B - First words", "sync, unfinished: A"), phone.steps())
        assertEquals(setOf("A", "B"), phone.unedited)
    }

    @Test fun whenTheAppIsLeftTheNextOnesOnThePhoneWait() {
        val phone = FakePhone(phone("A"), phone("B"), cloud("C")).apply { meanwhile["A"] = { onScreen = false } }
        app(phone)
        assertEquals(listOf("transcribe A on the phone", "A is now A - Title", "transcribe C", "C is now C - Title", "sync, unfinished: B"), phone.steps())
    }

    @Test fun withoutAConnectionTheOpenAppStillTranscribesOnThePhone() {
        val phone = FakePhone(cloud("A"), phone("B")).apply { online = false; onDrive += "B.m4a" }
        app(phone)
        assertEquals(listOf("transcribe A", "failed A", "transcribe B on the phone", "B is now B - First words", "retry: Offline", "sync failed"), phone.steps())
    }

    @Test fun afterAnOutageTheOpenAppGoesOnOnThePhone() {
        val phone = FakePhone(cloud("A"), cloud("B"), cloud("C"), phone("D")).apply { heard += listOf("A", "B").associateWith { Heard.Offline } }
        app(phone)
        assertEquals(listOf("transcribe A", "failed A", "transcribe B", "failed B", "transcribe D on the phone", "D is now D - Title"), phone.steps().take(6))
    }

    @Test fun afterAFailureTheOpenAppDoesNotAskForTitlesWithEveryRefresh() {
        val phone = FakePhone(done("A - First words")).apply { owed += "A - First words.m4a"; asksForTitles = false }
        app(phone)
        assertEquals(listOf("sync"), phone.log)
    }

    // --- only in the background worker ---

    @Test fun offScreenOnlyShortRecordingsAreTranscribedOnThePhone() {
        val phone = FakePhone(phone("A", early = true), phone("B"), cloud("C")).apply { unedited += listOf("A", "B", "C") }
        worker(phone)
        assertEquals(listOf("transcribe A on the phone", "A is now A - Title", "transcribe C", "C is now C - Title", "sync, unfinished: B"), phone.steps())
        assertEquals(setOf("A", "B", "C"), phone.unedited)   // the audio waits for the open app
        // Without titles from a service a short one has no reason to hurry.
        val plain = FakePhone(phone("A", early = true)).apply { cloudTitles = false }
        worker(plain)
        assertEquals(listOf("sync, unfinished: A"), plain.steps())
    }

    @Test fun withoutAConnectionTheWorkerBeginsNothing() {
        val phone = FakePhone(cloud("A"), phone("B", early = true)).apply { online = false }
        assertTrue(worker(phone).offline)
        assertEquals(listOf("retry: Offline"), phone.log)   // that run syncs with Drive too
        // Nothing to do for a service: only the sync, which makes up for itself.
        val idle = FakePhone(done("A - Title")).apply { online = false }
        assertFalse(worker(idle).offline)
        assertEquals(listOf("sync failed"), idle.log)
    }

    @Test fun anOutageInTheWorkerAlsoEndsWhatThePhoneWouldDo() {
        val phone = FakePhone(cloud("A"), cloud("B"), phone("C", early = true)).apply { heard += listOf("A", "B").associateWith { Heard.Offline } }
        worker(phone)
        assertEquals(listOf("transcribe A", "failed A", "transcribe B", "failed B", "retry: Offline", "sync, unfinished: A, B, C"), phone.steps())
    }

    @Test fun whenTheAppComesOnScreenTheWorkerLeavesThePhoneToIt() {
        val phone = FakePhone(phone("A", early = true), phone("B", early = true)).apply { meanwhile["A"] = { onScreen = true } }
        worker(phone)
        assertEquals(listOf("transcribe A on the phone", "A is now A - Title", "sync, unfinished: B"), phone.steps())
    }

    @Test fun changedAudioGetsAnotherRun() {
        val phone = FakePhone(cloud("A")).apply { heard["A"] = Heard.Changed }
        worker(phone)
        assertEquals(listOf("transcribe A", "run again", "sync, unfinished: A"), phone.steps())
    }

    // --- one recording, asked for by the user ---

    @Test fun transcribedOnceMoreARecordingIsNeverDeletedAndGetsANewTitle() = runBlocking<Unit> {
        val phone = FakePhone(done("A - Old"), done("B")).apply { heard["B"] = Heard.NoSpeech; read() }
        val run = phone.byHand()
        assertEquals(null, run.transcribe(phone.notes[0], asked = true))
        assertEquals(CloudFailure.Rejected, run.transcribe(phone.notes[1], asked = true))
        assertEquals(listOf("A - Title", "B"), phone.folder.map { it.baseName })
    }

    @Test fun withoutAListNothingIsDroppedFromWhatIsKnown() {
        val phone = FakePhone(FakeNote("A"))   // never read: as after the choice of another folder
        var asked = false
        val run = ProcessingRun(object : FakePhone.Host(phone) {
            override val needsNetwork get() = false
            override val transcribes get() = true
            override val asksForTitles get() = true
            override fun cloudOnly(note: FakeNote) = false
            override suspend fun toEdit(leave: Set<String>) = emptyList<FakeNote>()
            override suspend fun edit(leave: Set<String>) = false
            override fun withSpeech(open: List<FakeNote>): List<FakeNote> { asked = true; return open }
        })
        assertTrue(runBlocking { run.run() })
        assertFalse(asked)
        assertEquals(emptyList(), phone.log)
    }
}
