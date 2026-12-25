package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertSame
import kotlin.test.assertTrue

class WatchCopyTest {
    private val saved = WatchCopy("rec", "watch", "a.m4a", "AB", "10|5", 1, false,
        fileSha = "CD", textStamp = "a.m4a|12|5", folder = "folder-a")

    @Test fun changingFoldersCannotRelinkTheSameName() {
        assertTrue(saved.inFolder("folder-a"))
        assertFalse(saved.inFolder("folder-b"))
        assertNull(saved.verifiedIn("folder-b") { error("must not read the unrelated file") })
        assertSame(saved, saved.verifiedIn("folder-a") { error("already bound") })
    }

    @Test fun theInboxDoesNotBelongToAnAudioFolder() {
        val pending = saved.copy(folder = "", pending = true)
        assertFalse(pending.inFolder(""))
        assertNull(pending.verifiedIn("folder-a") { error("not flushed") })
    }

    @Test fun aLegacyCopyNeedsMatchingAudioAndFreshMetadata() {
        val old = saved.copy(folder = "")
        assertFalse(old.inFolder("folder-a"))
        assertNull(old.verifiedIn("folder-b") { "ef" })
        assertNull(old.copy(fileSha = "").verifiedIn("folder-b") { "" })
        for (sha in listOf("ab", "cd")) {
            val bound = old.verifiedIn("folder-a") { sha }!!
            assertTrue(bound.inFolder("folder-a"))
            assertEquals("", bound.textStamp)
            assertNull(bound.cachedAudio(10, 5))
        }
    }

    @Test fun anOlderCopyFollowsARenameAndCanStillBeLinked() {
        val old = saved.copy(folder = "")
        val renamed = old.renamedTo("folder-a", "b.m4a")
        assertEquals("b.m4a", renamed.name)
        assertTrue(renamed.mayBeIn("folder-a"))
        assertTrue(renamed.verifiedIn("folder-a") { "cd" }!!.inFolder("folder-a"))
        assertEquals("", saved.renamedTo("folder-a", "b.m4a").fileSha)
        assertFalse(saved.mayBeIn("folder-b"))
    }

    @Test fun aMissIsRememberedOnlyForAFileWithATime() {
        val old = saved.copy(folder = "")
        assertEquals("folder-a|a.m4a|10|5", old.missKey("folder-a", 10, 5))
        assertEquals("", old.missKey("folder-a", 10, 0))
    }

    @Test fun anUnknownTimestampCannotHideASameSizeEdit() {
        assertEquals("CD", saved.cachedAudio(10, 5))
        assertNull(saved.cachedAudio(9, 5))
        assertNull(saved.cachedAudio(10, 6))
        assertNull(saved.copy(stamp = "10|0").cachedAudio(10, 0))
    }

    @Test fun aLookHasNothingWhileTheWatchHasWhatIsHere() {
        // The watch confirmed the text, and the audio here is the audio there.
        val same = saved.copy(sha = "CD", textWant = "t1", textSha = "T1")
        fun news(c: WatchCopy, audio: Boolean = true) = c.mayHaveNews("folder-a", 10, 5, 12, 5, audio)
        assertFalse(news(same))
        assertFalse(same.mayHaveNews("folder-b", 10, 5, 12, 5, true))
        assertFalse(same.copy(pending = true).mayHaveNews("folder-a", 10, 5, 12, 5, true))
        // The transcript changed, went away, or its provider gives no time.
        assertTrue(same.mayHaveNews("folder-a", 10, 5, 13, 5, true))
        assertTrue(same.mayHaveNews("folder-a", 10, 5, null, null, true))
        assertTrue(same.copy(textStamp = "a.m4a|12|0").mayHaveNews("folder-a", 10, 5, 12, 0, true))
        // A rename carries the new title.
        assertTrue(same.copy(name = "b.m4a").mayHaveNews("folder-a", 10, 5, 12, 5, true))
        // Sent before, not confirmed yet.
        assertTrue(news(same.copy(textSha = "")))
    }

    @Test fun editedAudioIsNewsOnlyWhenItGoesBack() {
        val edited = saved.copy(textWant = "t1", textSha = "t1")   // the watch holds AB, the file here is CD
        assertTrue(edited.mayHaveNews("folder-a", 10, 5, 12, 5, audio = true))
        assertFalse(edited.mayHaveNews("folder-a", 10, 5, 12, 5, audio = false))
        // A file that changed since it was read may be different audio.
        assertTrue(edited.copy(sha = "CD").mayHaveNews("folder-a", 11, 5, 12, 5, audio = true))
        assertFalse(edited.copy(sha = "CD").mayHaveNews("folder-a", 11, 5, 12, 5, audio = false))
    }

    @Test fun anOlderCopyIsLookedAtUntilItsFileFailed() {
        val old = saved.copy(folder = "")
        assertTrue(old.mayHaveNews("folder-a", 10, 5, 12, 5, audio = false))
        assertFalse(old.copy(miss = "folder-a|a.m4a|10|5").mayHaveNews("folder-a", 10, 5, 12, 5, audio = false))
        assertTrue(old.copy(miss = "folder-a|a.m4a|10|5").mayHaveNews("folder-a", 10, 6, 12, 5, audio = false))
    }

    @Test fun aDeletedRecordingOnlyWaitsToBeToldToTheWatch() {
        val gone = saved.copy(deleted = 1_000)
        assertTrue(gone.isDeleted)
        assertFalse(saved.isDeleted)
        // It belongs to no file any more: a new file of its name is not taken for it.
        assertFalse(gone.inFolder("folder-a"))
        assertFalse(gone.mayBeIn("folder-a"))
        assertNull(gone.verifiedIn("folder-a") { error("must not read") })
        assertFalse(gone.mayHaveNews("folder-a", 10, 5, 13, 6, audio = true))
        // Brought back from "Recently deleted" before the watch was told.
        assertTrue(gone.wasDeletedAs("folder-a", "a.m4a"))
        assertFalse(gone.wasDeletedAs("folder-b", "a.m4a"))
        assertFalse(gone.wasDeletedAs("folder-a", "b.m4a"))
        assertFalse(saved.wasDeletedAs("folder-a", "a.m4a"))
        // A watch that never answers is not told for ever.
        assertFalse(gone.deletionExpired(1_000 + WatchCopy.DELETION_KEPT_MS))
        assertTrue(gone.deletionExpired(1_001 + WatchCopy.DELETION_KEPT_MS))
        assertFalse(saved.deletionExpired(Long.MAX_VALUE))
    }

    // --- "Full sync" on the watch ---

    @Test fun aRecordingListedWithoutAudioIsNeverOffered() {
        val listed = saved.copy(sha = "", textWant = "t1", textSha = "t1")
        assertFalse(listed.holdsAudio)
        assertFalse(listed.mayHaveNews("folder-a", 10, 5, 12, 5, audio = true))
        assertTrue(listed.mayHaveNews("folder-a", 10, 5, 13, 6, audio = false))   // its transcript still follows
    }

    @Test fun onlyWhatTheWatchDoesNotListIsAdded() {
        val names = listOf("2026-12-01 0900 - A.m4a", "2026-12-03 0900 - C.m4a", "2026-12-02 0900 - B.m4a")
        val linked = listOf(saved.copy(name = "2026-12-02 0900 - B.m4a"))
        assertEquals(listOf("2026-12-03 0900 - C.m4a", "2026-12-01 0900 - A.m4a"), WatchCopy.unlisted(names, linked, 10))
        assertEquals(listOf("2026-12-03 0900 - C.m4a"), WatchCopy.unlisted(names, linked, 1))   // the newest first when room is short
        assertTrue(WatchCopy.unlisted(names, linked, 0).isEmpty())
        assertTrue(WatchCopy.unlisted(names, linked, -5).isEmpty())
        // An empty folder listing adds nothing and, like every listing, takes nothing away.
        assertTrue(WatchCopy.unlisted(emptyList(), linked, 10).isEmpty())
    }

    @Test fun theStartComesFromTheNameOrTheFile() {
        val zone = java.time.ZoneId.of("Europe/Berlin")
        assertEquals("2026-12-24T09:02:00+01:00", WatchCopy.startedOf("2026-12-24 0902 - Shopping list.m4a", 0, zone))
        assertEquals("2026-07-01T12:00:00+02:00", WatchCopy.startedOf("Interview.mp3", 1_782_900_000_000, zone))
    }

    @Test fun aStarSetOrTakenAwayIsNews() {
        val same = saved.copy(sha = "CD", textWant = "t1", textSha = "t1")
        assertFalse(same.mayHaveNews("folder-a", 10, 5, 12, 5, audio = false))
        assertTrue(same.mayHaveNews("folder-a", 10, 5, 12, 5, audio = false, starred = true))
        val starred = same.copy(textStamp = same.textStampOf(12, 5, starred = true))
        assertFalse(starred.mayHaveNews("folder-a", 10, 5, 12, 5, audio = false, starred = true))
        assertTrue(starred.mayHaveNews("folder-a", 10, 5, 12, 5, audio = false))
    }

    @Test fun aDeletedRecordingWhoseFileIsBackIsTheWatchsWhenItIsThatRecording() {
        // What the watch lists without audio is the file of that name: nothing is read to say so.
        val listed = saved.copy(sha = "", deleted = 1_000)
        assertTrue(listed.isBack { error("must not read the file") })
        // Audio the watch holds: only the same audio is that recording.
        val held = saved.copy(deleted = 1_000)
        assertTrue(held.isBack { "ab" })
        assertFalse(held.isBack { "ef" })
        assertFalse(held.isBack { "" })
        // Only ever asked for one that was deleted.
        assertFalse(saved.isBack { "ab" })
    }
}
