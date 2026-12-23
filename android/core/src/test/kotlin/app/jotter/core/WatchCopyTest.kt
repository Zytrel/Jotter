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
}
