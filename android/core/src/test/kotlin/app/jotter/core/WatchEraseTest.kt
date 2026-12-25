package app.jotter.core

import java.time.LocalDateTime
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class WatchEraseTest {
    private val request = WatchErase.Request("3f2b7c0e-6c1f", LocalDateTime.of(2026, 12, 24, 9, 2, 41))
    private val name = "2026-12-24 0902 - Shopping list.m4a"
    private val copy = WatchCopy(request.id, "watch", name, "AB", "", 1, false, folder = "folder-a")

    private fun step(copy: WatchCopy? = this.copy, folder: String = "folder-a", files: List<String> = listOf(name), starred: Boolean = false) =
        WatchErase.step(request, copy, folder, files) { starred }

    @Test fun theRequestIsRead() {
        assertEquals(request, WatchErase.parse("""{"v":1,"id":"3f2b7c0e-6c1f","startedAt":"2026-12-24T09:02:41+01:00"}"""))
        assertNull(WatchErase.parse("""{"v":2,"id":"3f2b7c0e-6c1f","startedAt":"2026-12-24T09:02:41+01:00"}"""))
        assertNull(WatchErase.parse("""{"v":1,"id":"../x","startedAt":"2026-12-24T09:02:41+01:00"}"""))
        assertNull(WatchErase.parse("""{"v":1,"id":"3f2b7c0e-6c1f","startedAt":"yesterday"}"""))
        assertNull(WatchErase.parse("3f2b7c0e-6c1f"))
    }

    @Test fun aRequestIsNotedWithItsTimeAndItsWatch() {
        val payload = """{"v":1,"id":"3f2b7c0e-6c1f","startedAt":"2026-12-24T09:02:41+01:00"}"""
        val value = WatchErase.note(1_000, "watch", payload)
        assertEquals(WatchErase.Noted(1_000, "watch", request), WatchErase.noted(request.id, value))
        assertNull(WatchErase.noted("another-id-1", value))            // noted under an id it is not for
        assertNull(WatchErase.noted(request.id, "watch\n$payload"))     // without its time
        assertNull(WatchErase.noted(request.id, "soon\nwatch\n$payload"))
        assertNull(WatchErase.noted(request.id, "1000\nwatch\nnothing"))
    }

    @Test fun aRequestTheWatchDidNotSayAgainForADayDoesNotStand() {
        val noted = WatchErase.Noted(1_000_000, "watch", request)
        assertTrue(noted.stands(1_000_000))
        assertTrue(noted.stands(1_000_000 + WatchErase.NOTED_MS))
        assertFalse(noted.stands(1_000_001 + WatchErase.NOTED_MS))
        assertTrue(noted.stands(999_000))   // the clock was set back a little: it came just now
    }

    @Test fun theRecordingTheWatchDeletedIsDeletedHere() {
        assertEquals(WatchErase.Step.Delete, step())
        // Still without a title, and with the counter of a second recording of that minute.
        val plain = "2026-12-24 0902 (2).m4a"
        assertEquals(WatchErase.Step.Delete, step(copy.copy(name = plain), files = listOf(plain)))
    }

    @Test fun aStarredRecordingStays() {
        assertEquals(WatchErase.Step.Keep, step(starred = true))
    }

    @Test fun nothingIsDeletedThatIsNotKnownToBeThatRecording() {
        assertEquals(WatchErase.Step.Keep, step(copy = null))
        assertEquals(WatchErase.Step.Keep, step(copy.copy(deleted = 5)))
        assertEquals(WatchErase.Step.Keep, step(folder = "folder-b"))
        assertEquals(WatchErase.Step.Keep, step(copy.copy(folder = "")))   // an older link that was never proven
        assertEquals(WatchErase.Step.Keep, step(files = emptyList()))
        // A file of that name from another time is another recording.
        val other = "2026-12-23 1810 - Shopping list.m4a"
        assertEquals(WatchErase.Step.Keep, step(copy.copy(name = other), files = listOf(other)))
    }

    @Test fun aNameWithoutATimeIsStillTheLinkedRecording() {
        val renamed = "Shopping list.m4a"
        assertEquals(WatchErase.Step.Delete, step(copy.copy(name = renamed), files = listOf(renamed)))
    }

    @Test fun whatCannotBeToldNowWaits() {
        assertEquals(WatchErase.Step.Wait, step(copy.copy(pending = true, folder = "")))
        assertEquals(WatchErase.Step.Wait, step(folder = ""))
    }
}
