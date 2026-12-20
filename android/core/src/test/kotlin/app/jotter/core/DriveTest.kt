package app.jotter.core

import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

class DriveTest {
    private fun f(n: String, size: Long = 1, mod: Long = 1) = LocalFile(n, size, mod)

    @Test fun newFilesAreCreated() {
        val p = DriveSyncPlanner.plan(listOf(f("a.m4a"), f("a.txt"), f("x.tmp")), emptyMap())
        assertEquals(listOf("a.m4a", "a.txt"), p.create.map { it.name })
    }

    @Test fun changedFilesAreUpdated() {
        val st = mapOf("a.txt" to SyncEntry("id1", 1, 1), "b.txt" to SyncEntry("id2", 1, 1))
        val p = DriveSyncPlanner.plan(listOf(f("a.txt", size = 5), f("b.txt")), st)
        assertEquals(listOf("a.txt"), p.update.map { it.first.name })
        assertTrue(p.create.isEmpty() && p.trash.isEmpty())
    }

    @Test fun renamedFileIsCreatedAndOldOneTrashed() {
        val p = DriveSyncPlanner.plan(listOf(f("new.m4a")), mapOf("old.m4a" to SyncEntry("id", 1, 1)))
        assertEquals(listOf("new.m4a"), p.create.map { it.name })
        assertEquals(listOf("old.m4a"), p.trash.map { it.first })
    }

    @Test fun emptyListingNeverTrashes() {
        assertTrue(DriveSyncPlanner.plan(emptyList(), mapOf("a.txt" to SyncEntry("id", 1, 1))).isEmpty)
    }

    @Test fun createUploadsMultipartWithBearerToken() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"id":"F1"}"""))
            val api = DriveApi({ "tok" }, s.url("/").toString().trimEnd('/'))
            val id = api.create("FOLDER", "a.txt", "text/plain") { "hello".byteInputStream() }
            assertEquals("F1", id)
            val r = s.takeRequest()
            assertEquals("Bearer tok", r.getHeader("Authorization"))
            assertTrue(r.path!!.startsWith("/upload/drive/v3/files?uploadType=multipart"))
            val body = r.body.readUtf8()
            assertTrue(body.contains("\"parents\":[\"FOLDER\"]") && body.contains("hello"))
        }
    }

    @Test fun findOrCreateFolderReusesExisting() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"files":[{"id":"EXIST"}]}"""))
            assertEquals("EXIST", DriveApi({ "t" }, s.url("/").toString().trimEnd('/')).findOrCreateFolder("Jotter"))
            assertEquals(1, s.requestCount)
        }
    }

    @Test fun findOrCreateFolderCreatesWhenMissing() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"files":[]}"""))
            s.enqueue(MockResponse().setBody("""{"id":"NEW"}"""))
            assertEquals("NEW", DriveApi({ "t" }, s.url("/").toString().trimEnd('/')).findOrCreateFolder("Jotter"))
        }
    }

    @Test fun errorsCarryTheCode() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setResponseCode(403).setBody("""{"error":{"message":"nope"}}"""))
            val e = assertFailsWith<DriveException> { DriveApi({ "t" }, s.url("/").toString().trimEnd('/')).accountEmail() }
            assertEquals(403, e.code)
            assertTrue(e.message!!.contains("nope"))
        }
    }

    @Test fun trashOfMissingFileIsFine() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setResponseCode(404).setBody("{}"))
            DriveApi({ "t" }, s.url("/").toString().trimEnd('/')).trash("gone")
        }
    }
}
