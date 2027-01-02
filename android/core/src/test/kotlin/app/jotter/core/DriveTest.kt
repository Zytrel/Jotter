package app.jotter.core

import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

class DriveTest {
    @Test fun createUploadsMultipartWithBearerToken() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"id":"F1","name":"a.txt","mimeType":"text/plain","size":"5","md5Checksum":"abc","createdTime":"2026-12-20T10:00:00.000Z","modifiedTime":"2026-12-20T10:00:01.500Z"}"""))
            val api = DriveApi({ "tok" }, s.url("/").toString().trimEnd('/'))
            val id = api.create("FOLDER", "a.txt", "text/plain") { "hello".byteInputStream() }
            assertEquals("F1", id.id)
            assertEquals(5, id.size)
            assertEquals("abc", id.md5)
            assertEquals(1_797_760_801_500, id.modified)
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

    @Test fun listFollowsPagesAndParsesFiles() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"nextPageToken":"P2","files":[{"id":"1","name":"a.txt","mimeType":"text/plain","size":"3"}]}"""))
            s.enqueue(MockResponse().setBody("""{"files":[{"id":"2","name":"b.m4a","mimeType":"audio/mp4","size":"9","md5Checksum":"m"}]}"""))
            val files = DriveApi({ "t" }, s.url("/").toString().trimEnd('/')).list("FOLD")
            assertEquals(listOf("1", "2"), files.map { it.id })
            assertEquals("m", files[1].md5)
            val first = s.takeRequest().requestUrl!!
            assertTrue(first.queryParameter("q")!!.contains("'FOLD' in parents") && first.queryParameter("q")!!.contains("trashed = false"))
            assertEquals("P2", s.takeRequest().requestUrl!!.queryParameter("pageToken"))
        }
    }

    @Test fun theDigestOfTheOriginalIsReadOnlyNextToAValidEditMark() {
        val sha = "ab".repeat(32)
        val origin = "CD".repeat(32)
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"files":[
                {"id":"1","name":"a.m4a","mimeType":"audio/mp4","size":"3","sha256Checksum":"$sha","properties":{"jotterAudio":"NT:${sha.uppercase()}","jotterOrigin":"${origin.lowercase()}"}},
                {"id":"2","name":"b.m4a","mimeType":"audio/mp4","size":"3","sha256Checksum":"$sha","properties":{"jotterAudio":"NT:${"00".repeat(32)}","jotterOrigin":"$origin"}},
                {"id":"3","name":"c.m4a","mimeType":"audio/mp4","size":"3","sha256Checksum":"$sha","properties":{"jotterAudio":"N:${sha.uppercase()}","jotterOrigin":"not a digest"}},
                {"id":"4","name":"d.m4a","mimeType":"audio/mp4","size":"3","sha256Checksum":"$sha","properties":{"jotterAudio":"NTDR:${sha.uppercase()}"}}
            ]}"""))
            val files = DriveApi({ "t" }, s.url("/").toString().trimEnd('/')).list("FOLD")
            assertEquals(listOf("NT", "", "N", "NTDR"), files.map { it.audioMark })
            assertEquals(listOf(origin, "", "", ""), files.map { it.audioOrigin })   // the mark of "b" belongs to other content
        }
    }

    @Test fun anEditedRecordingIsUploadedWithItsMarkAndTheDigestOfItsOriginal() {
        val file = """{"id":"F1","name":"a.m4a","mimeType":"audio/mp4","size":"5"}"""
        MockWebServer().use { s ->
            repeat(3) { s.enqueue(MockResponse().setBody(file)) }
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'))
            api.create("FOLDER", "a.m4a", "audio/mp4", AudioProps("N:AA", "BB")) { "audio".byteInputStream() }
            assertTrue(s.takeRequest().body.readUtf8().contains(""""properties":{"jotterAudio":"N:AA","jotterOrigin":"BB"}"""))
            api.create("FOLDER", "a.m4a", "audio/mp4", AudioProps("N:AA")) { "audio".byteInputStream() }
            assertTrue(s.takeRequest().body.readUtf8().contains(""""properties":{"jotterAudio":"N:AA"}"""))
            // New content whose original is not known: an origin left on the Drive file must not stay.
            api.updateContent("F1", "audio/mp4", AudioProps("NT:CC")) { "audio".byteInputStream() }
            assertTrue(s.takeRequest().body.readUtf8().contains(""""properties":{"jotterAudio":"NT:CC","jotterOrigin":null}"""))
        }
    }

    @Test fun everyUploadCanSayWhenTheFileWasEditedAndTheTimeOnlyCountsForThatContent() {
        fun file(properties: String, size: String = "5", modified: String = "2026-12-24T12:00:00.000Z") =
            """{"id":"F1","name":"a.txt","mimeType":"text/plain","size":"$size","modifiedTime":"$modified","properties":{$properties}}"""
        val edited = """"jotterEdited":"1798106400000|5""""
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody(file(edited))); s.enqueue(MockResponse().setBody(file(edited)))
            s.enqueue(MockResponse().setBody("""{"files":[${file(edited, size = "6")},${file(""""jotterEdited":"soon|5"""")},${file(""""jotterRead":"1"""")},${file(edited, modified = "2026-12-24T09:00:00.000Z")}]}"""))
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'))
            val value = EditTime.value(LocalFile("a.txt", 5, 1798106400000))
            assertEquals("1798106400000|5", value)
            assertEquals(null, EditTime.value(LocalFile("a.txt", 5, 0)))   // the folder gave no time
            assertEquals(1798106400000, api.create("FOLDER", "a.txt", "text/plain", noteId = "N-1", edited = value) { "hello".byteInputStream() }.edited)
            assertTrue(s.takeRequest().body.readUtf8().contains(""""properties":{"jotterNote":"N-1","jotterEdited":"1798106400000|5"}"""))
            api.updateContent("F1", "text/plain", edited = value) { "hello".byteInputStream() }
            assertTrue(s.takeRequest().body.readUtf8().contains("""{"properties":{"jotterEdited":"1798106400000|5"}}"""))
            // Replaced since by a version that does not record it (the property was left behind), malformed, missing: no edit time.
            // A device clock that runs ahead cannot claim an edit after the upload itself.
            assertEquals(listOf(0L, 0L, 0L, 1798102800000), api.list("FOLD").map { it.edited })
        }
    }

    @Test fun theRecordingDateGoesUpWithANewFile() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"id":"F1","name":"a.m4a","properties":{"jotterRecorded":"2026-12-21T05:03"}}"""))
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'))
            assertEquals("2026-12-21T05:03", api.create("FOLDER", "a.m4a", "audio/mp4", noteId = "N-1", recorded = "2026-12-21T05:03") { "hello".byteInputStream() }.recorded)
            assertTrue(s.takeRequest().body.readUtf8().contains(""""properties":{"jotterNote":"N-1","jotterRecorded":"2026-12-21T05:03"}"""))
        }
    }

    @Test fun theNoteIdIsUploadedSetAndRead() {
        val file = """{"id":"F1","name":"a.m4a","mimeType":"audio/mp4","size":"5","properties":{"jotterNote":"N-1"}}"""
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody(file)); s.enqueue(MockResponse().setBody("""{"id":"F1"}""")); s.enqueue(MockResponse().setBody("""{"files":[$file,{"id":"F2","name":"b.m4a","properties":{"jotterNote":"bad id!"}}]}"""))
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'))
            assertEquals("N-1", api.create("FOLDER", "a.m4a", "audio/mp4", noteId = "N-1") { "audio".byteInputStream() }.noteId)
            assertTrue(s.takeRequest().body.readUtf8().contains(""""properties":{"jotterNote":"N-1"}"""))
            api.setNoteId("F1", "N-2")
            val patch = s.takeRequest()
            assertEquals("PATCH", patch.method)
            assertEquals("""{"properties":{"jotterNote":"N-2"}}""", patch.body.readUtf8())   // only the id, never the other properties
            assertEquals(listOf("N-1", ""), api.list("FOLD").map { it.noteId })   // an id that is not plain is ignored
        }
    }

    @Test fun theOriginalVersionIsKeptForeverNamedAndDownloaded() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("""{"id":"R1"}""")); s.enqueue(MockResponse().setBody("""{"id":"F1"}""")); s.enqueue(MockResponse().setBody("original"))
            s.enqueue(MockResponse().setBody("""{"files":[{"id":"F1","name":"a.m4a","headRevisionId":"R2","properties":{"jotterOriginRev":"R1"}},{"id":"F2","name":"b.m4a","properties":{"jotterOriginRev":"../x?y"}}]}"""))
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'))
            api.keepOriginal("F1", "R1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")
            val keep = s.takeRequest()
            assertEquals("PATCH", keep.method)
            assertTrue(keep.path!!.startsWith("/drive/v3/files/F1/revisions/R1"))
            assertEquals("""{"keepForever":true}""", keep.body.readUtf8())
            assertEquals("""{"properties":{"jotterOriginRev":"R1","jotterOriginSha":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"}}""", s.takeRequest().body.readUtf8())
            val out = java.io.ByteArrayOutputStream()
            api.downloadRevision("F1", "R1", out)
            assertEquals("original", out.toString())
            assertTrue(s.takeRequest().path!!.startsWith("/drive/v3/files/F1/revisions/R1?alt=media"))
            val files = api.list("FOLD")
            assertEquals(listOf("R1", ""), files.map { it.originRevision })   // a value that is not a plain id is ignored
            assertEquals("R2", files[0].headRevision)
        }
    }

    @Test fun downloadStreamsTheContent() {
        MockWebServer().use { s ->
            s.enqueue(MockResponse().setBody("hello"))
            val out = java.io.ByteArrayOutputStream()
            DriveApi({ "t" }, s.url("/").toString().trimEnd('/')).download("X", out)
            assertEquals("hello", out.toString())
            assertTrue(s.takeRequest().path!!.contains("alt=media"))
        }
    }

    @Test fun aSlowTransferIsNotCutOffButAnOrdinaryRequestKeepsItsLimit() {
        MockWebServer().use { s ->
            val http = okhttp3.OkHttpClient.Builder().callTimeout(300, java.util.concurrent.TimeUnit.MILLISECONDS).build()
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'), http)
            // 8 bytes every 200 ms: about a second in all, far past the limit of an ordinary request.
            s.enqueue(MockResponse().setBody("x".repeat(40)).throttleBody(8, 200, java.util.concurrent.TimeUnit.MILLISECONDS))
            val out = java.io.ByteArrayOutputStream()
            api.download("X", out)
            assertEquals(40, out.size())
            s.enqueue(MockResponse().setBody("""{"files":[]}""").setHeadersDelay(2, java.util.concurrent.TimeUnit.SECONDS))
            assertFailsWith<java.io.IOException> { api.list("F") }
        }
    }

    @Test fun theChangesAreAskedForWithOneSmallRequest() {
        MockWebServer().use { s ->
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'))
            s.enqueue(MockResponse().setBody("""{"startPageToken":"41"}"""))
            assertEquals("41", api.startPageToken())
            assertTrue(s.takeRequest().path!!.startsWith("/drive/v3/changes/startPageToken"))

            s.enqueue(MockResponse().setBody("""{"newStartPageToken":"41","changes":[]}"""))
            assertEquals("41", api.changedSince("41"))   // nothing changed: the marker for the next question
            val asked = s.takeRequest().requestUrl!!
            assertEquals("41", asked.queryParameter("pageToken"))
            assertEquals("1", asked.queryParameter("pageSize"))
            assertEquals("true", asked.queryParameter("includeRemoved"))

            s.enqueue(MockResponse().setBody("""{"newStartPageToken":"42","changes":[{"fileId":"X"}]}"""))
            assertEquals(null, api.changedSince("41"))
            s.enqueue(MockResponse().setBody("""{"nextPageToken":"P2","changes":[]}"""))
            assertEquals(null, api.changedSince("41"))   // more pages
            s.enqueue(MockResponse().setBody("""{"changes":[]}"""))
            assertEquals(null, api.changedSince("41"))   // no marker to go on with
            s.enqueue(MockResponse().setBody("""{}"""))
            assertFailsWith<DriveException> { api.startPageToken() }
        }
    }

    @Test fun onlyRequestsThatChangeDriveCountAsWrites() {
        MockWebServer().use { s ->
            val api = DriveApi({ "t" }, s.url("/").toString().trimEnd('/'))
            s.enqueue(MockResponse().setBody("""{"files":[]}"""))
            s.enqueue(MockResponse().setBody("""{"newStartPageToken":"1"}"""))
            s.enqueue(MockResponse().setBody("hello"))
            api.list("F"); api.changedSince("1"); api.download("X", java.io.ByteArrayOutputStream())
            assertEquals(0, api.writes)
            s.enqueue(MockResponse().setBody("""{"id":"X"}"""))
            api.markRead("X")
            assertEquals(1, api.writes)
            s.enqueue(MockResponse().setResponseCode(500).setBody("{}"))
            assertFailsWith<DriveException> { api.setStar("X", "1") }   // it may have arrived all the same
            assertEquals(2, api.writes)
        }
    }
}
