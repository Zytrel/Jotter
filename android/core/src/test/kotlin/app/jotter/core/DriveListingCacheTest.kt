package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertSame

/** The same cases as DriveListingCacheTests of the Windows app. */
class DriveListingCacheTest {
    private class Changes : DriveChanges {
        var markers = 0
        var questions = 0
        var changed = false
        var fails: Exception? = null
        var asked: String? = null

        override fun startPageToken() = "start" + ++markers

        override fun changedSince(pageToken: String): String? {
            questions++; asked = pageToken
            fails?.let { throw it }
            return if (changed) null else "$pageToken+"
        }
    }

    private fun listing(name: String) = listOf(RemoteFile("id", name, "audio/mp4", 1, "md5", 1, 1))

    @Test fun theFirstLookReadsTheFolderAndTakesTheMarkerBefore() {
        val c = Changes(); val cache = DriveListingCache()
        val look = cache.look(c, "F")
        assertNull(look.known); assertEquals("start1", look.token)
        assertEquals(0, c.questions)
    }

    @Test fun withoutAChangeTheKeptListingIsUsedAgainAndAgain() {
        val c = Changes(); val cache = DriveListingCache()
        val files = listing("a.m4a")
        cache.keep("F", cache.look(c, "F"), files)
        val second = cache.look(c, "F")
        assertSame(files, second.known); assertEquals("start1", c.asked); assertEquals("start1+", second.token)
        cache.keep("F", second, second.known!!)
        val third = cache.look(c, "F")
        assertSame(files, third.known); assertEquals("start1+", c.asked)
        assertEquals(1, c.markers)
    }

    @Test fun anyChangeMeansTheWholeFolderIsReadWithANewMarker() {
        val c = Changes(); val cache = DriveListingCache()
        cache.keep("F", cache.look(c, "F"), listing("a.m4a"))
        c.changed = true
        val look = cache.look(c, "F")
        assertNull(look.known); assertEquals("start2", look.token)
    }

    @Test fun aListingCountsOnlyWhenTheSyncKeptIt() {
        // A sync that failed, was stopped or wrote to Drive does not keep its listing: the next look reads the folder.
        val c = Changes(); val cache = DriveListingCache()
        cache.keep("F", cache.look(c, "F"), listing("a.m4a"))
        assertNotNull(cache.look(c, "F").known)   // not kept after this look
        assertNull(cache.look(c, "F").known)
    }

    @Test fun anotherFolderAnOldListingOrAClockSetBackReadTheFolderAgain() {
        val c = Changes(); var time = 1_000_000_000L
        val cache = DriveListingCache({ time })
        cache.keep("F", cache.look(c, "F"), listing("a.m4a"))
        assertNull(cache.look(c, "G").known)

        cache.keep("F", cache.look(c, "F"), listing("a.m4a"))
        time += DriveListingCache.MAX_AGE_MS - 60_000
        val look = cache.look(c, "F")
        assertNotNull(look.known)
        cache.keep("F", look, look.known!!)
        time += 120_000   // the age counts from when the folder was read, not from the last look
        assertNull(cache.look(c, "F").known)

        cache.keep("F", cache.look(c, "F"), listing("a.m4a"))
        time -= 60_000
        assertNull(cache.look(c, "F").known)
    }

    @Test fun whenTheChangesCannotBeAskedForTheFolderIsReadAndNothingIsKept() {
        val c = Changes(); val cache = DriveListingCache()
        cache.keep("F", cache.look(c, "F"), listing("a.m4a"))
        c.fails = java.io.IOException("offline")
        val look = cache.look(c, "F")
        assertNull(look.known); assertNull(look.token)
        cache.keep("F", look, listing("a.m4a"))
        c.fails = null
        assertNull(cache.look(c, "F").known)
        assertEquals(1, c.questions)   // nothing was kept, so there was nothing to ask about
    }

    @Test fun droppedMeansTheFolderIsRead() {
        val c = Changes(); val cache = DriveListingCache()
        cache.keep("F", cache.look(c, "F"), listing("a.m4a"))
        cache.drop()
        assertNull(cache.look(c, "F").known)
        assertEquals(0, c.questions)
    }
}
