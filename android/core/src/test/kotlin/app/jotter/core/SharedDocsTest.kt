package app.jotter.core

import app.jotter.core.SharedCases.isNull
import app.jotter.core.SharedCases.str
import app.jotter.core.SharedCases.strings
import java.io.InputStream
import java.io.OutputStream
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.jupiter.api.TestFactory

/** The rules for transcripts as Google Docs, from testdata/shared/transcript-docs.json (the Windows tests run the same file). */
class SharedDocsTest {
    @Test fun optionAndHtml() {
        val all = SharedCases.file("transcript-docs.json")
        for (c in all.getValue("decode").jsonArray.map { it.jsonObject }) assertEquals(str(c["expect"]), DocsRule.decode(str(c["value"]))?.encode())
        for (c in all.getValue("html").jsonArray.map { it.jsonObject }) assertEquals(str(c["expect"]), TranscriptDocs.html(str(c["text"])!!))
    }

    @TestFactory fun passes() = SharedCases.tests("transcript-docs.json", "passes") { _, c ->
        val local = str(c["local"])!!.split('|')
        var rule = DocsRule(local[0] == "1", local[1].toLong(), local.size > 2)
        val drive = FakeDocs()
        drive.fail = str(c["fail"])
        drive.option = str(c["main"])
        for (f in c.getValue("files").jsonArray) drive.main += drive.file(f)
        str(c["folder"])?.let { drive.main += drive.folder("DOCS", "Transcripts", it).copy(docsTrash = str(c["trash"]).orEmpty()) }
        for (d in c.getValue("docs").jsonArray) drive.docs += drive.doc(d)
        c["other"]?.let { other -> drive.onWrite = { drive.docs.add(0, drive.doc(other).copy(created = 0)) } }
        if ("offMeanwhile" in c && isNull(c["offMeanwhile"])) drive.onWrite = { drive.trashed = drive.main.removeAt(drive.main.lastIndex).copy(docsMark = "0|7", docsTrash = "7|1"); drive.option = "0|7" }
        else c["offMeanwhile"]?.jsonArray?.let { off -> drive.onWrite = { drive.main += drive.main.removeAt(drive.main.lastIndex).copy(docsMark = str(off[0])!!, docsTrash = str(off[1]).orEmpty()) } }
        val listing = drive.main.toList()
        if ("early" in c) { drive.onWrite!!(); drive.onWrite = null }
        val newer = c["newer"]
        if (!isNull(newer)) drive.main += drive.file(newer!!)

        val docs = TranscriptDocs()
        rule = docs.sync(drive, "MAIN", listing, rule)
        assertEquals(strings(c["expect"]), drive.calls.toList())
        assertEquals(str(c["option"]), rule.encode())
        str(c["removeBeforeAgain"])?.let { id -> assertTrue(drive.main.removeAll { it.id == id }) }
        drive.calls.clear()
        rule = docs.sync(drive, "MAIN", if (isNull(newer)) drive.main.toList() else listing, rule)
        assertEquals(strings(c["again"]), drive.calls.toList())
        assertEquals(str(c["optionAgain"] ?: c["option"]), rule.encode())
    }

    @Test fun aDocIsSentAsHtmlToBeConverted() {
        MockWebServer().use { s ->
            repeat(2) { s.enqueue(MockResponse().setBody("""{"id":"D1","name":"Milk","mimeType":"${TranscriptDocs.DOC_MIME}","properties":{"jotterNote":"n1","jotterDocOf":"aa"}}""")) }
            val api = DriveApi({ "tok" }, s.url("/").toString().trimEnd('/'))
            val doc = api.writeDoc(null, "DOCS", "Milk", "<p>x</p>", "n1", "aa")
            assertEquals(listOf("n1", "aa"), listOf(doc.noteId, doc.docOf))
            api.writeDoc("D1", "DOCS", "Milk", "<p>y</p>", "n1", "bb")
            val made = s.takeRequest()
            assertEquals("POST", made.method)
            assertTrue(made.path!!.startsWith("/upload/drive/v3/files?uploadType=multipart"))
            val body = made.body.readUtf8()
            assertTrue("\"parents\":[\"DOCS\"]" in body && "\"mimeType\":\"${TranscriptDocs.DOC_MIME}\"" in body && "text/html" in body && "<p>x</p>" in body)
            val again = s.takeRequest()
            assertEquals("PATCH", again.method)
            assertTrue(again.path!!.startsWith("/upload/drive/v3/files/D1?uploadType=multipart"))
            assertTrue("parents" !in again.body.readUtf8())
        }
    }

    /** The Jotter folder and the docs folder; writes down every request. */
    private class FakeDocs : DocsDrive {
        val main = mutableListOf<RemoteFile>()
        val docs = mutableListOf<RemoteFile>()
        val calls = mutableListOf<String>()
        var onWrite: (() -> Unit)? = null
        var fail: String? = null
        var option: String? = null   // on the Jotter folder
        var trashed: RemoteFile? = null   // the docs folder in the trash: Drive still gives its properties
        private var clock = 0L
        private var next = 100

        private fun new(id: String, name: String, mime: String, md5: String) = RemoteFile(id, name, mime, 1, md5, ++clock, clock)
        fun file(f: JsonElement) = f.jsonArray.let { new(str(it[0])!!, str(it[1])!!, "text/plain", str(it[3])!!).copy(noteId = str(it[2]).orEmpty()) }
        fun doc(d: JsonElement) = d.jsonArray.let { new(str(it[0])!!, str(it[1])!!, TranscriptDocs.DOC_MIME, "").copy(noteId = str(it[2]).orEmpty(), docOf = str(it[3]).orEmpty()) }
        fun folder(id: String, name: String, mark: String) = new(id, name, DriveApi.FOLDER_MIME, "").copy(docsMark = mark)

        override fun list(folderId: String): List<RemoteFile> {
            calls += if (folderId == "MAIN") "list folder" else "list docs"
            return (if (folderId == "MAIN") main else docs).toList()
        }
        override fun createMarkedFolder(parentId: String, name: String, key: String, value: String): RemoteFile {
            assertEquals("MAIN" to TranscriptDocs.FOLDER_PROPERTY, parentId to key)
            calls += "make folder $name $value"
            return folder("DOCS", name, value).also { main += it }
        }
        override fun writeDoc(docId: String?, folderId: String, name: String, html: String, noteId: String, docOf: String): RemoteFile {
            calls += "write ${docId ?: "new"} $name"
            assertEquals("DOCS", folderId)
            assertTrue("<p>text of " in html)
            if (name == fail) throw java.io.IOException("refused")
            onWrite?.invoke(); onWrite = null
            val doc = new(docId ?: "D${next++}", name, TranscriptDocs.DOC_MIME, "").copy(noteId = noteId, docOf = docOf)
            val at = docs.indexOfFirst { it.id == docId }
            if (at >= 0) docs[at] = doc.copy(created = docs[at].created) else docs += doc
            return doc
        }
        override fun rename(id: String, name: String): RemoteFile {
            calls += "rename $id $name"
            val at = docs.indexOfFirst { it.id == id }
            docs[at] = docs[at].copy(name = name)
            return docs[at]
        }
        override fun trash(id: String) { calls += "trash $id"; if (id == fail) throw java.io.IOException("refused"); assertTrue((if (id == "DOCS") main else docs).removeAll { it.id == id }) }
        override fun property(id: String, key: String): String? {
            if (id == "DOCS") {
                val folder = main.firstOrNull { it.id == id } ?: trashed!!
                calls += if (key == TranscriptDocs.TRASH_PROPERTY) "check trash mark" else "check option"
                return (if (key == TranscriptDocs.TRASH_PROPERTY) folder.docsTrash else folder.docsMark).ifEmpty { null }
            }
            assertEquals("MAIN" to TranscriptDocs.FOLDER_PROPERTY, id to key)
            calls += "read option"
            return option
        }
        override fun setProperty(id: String, key: String, value: String) {
            if (id == "MAIN" && key == TranscriptDocs.FOLDER_PROPERTY) { calls += "set main $value"; option = value; return }
            assertEquals("DOCS", id)
            val at = main.indexOfFirst { it.id == id }
            if (key == TranscriptDocs.TRASH_PROPERTY) { calls += "trash mark $value"; main[at] = main[at].copy(docsTrash = value); return }
            assertEquals(TranscriptDocs.FOLDER_PROPERTY, key)
            calls += "set $value"
            main[at] = main[at].copy(docsMark = value)
        }
        override fun download(id: String, sink: OutputStream) = sink.write("text of $id".toByteArray())

        override fun create(folderId: String, name: String, mime: String, audio: AudioProps?, noteId: String?, edited: String?, recorded: String?, content: () -> InputStream) = error("not used")
        override fun updateContent(id: String, mime: String, audio: AudioProps?, edited: String?, content: () -> InputStream) = error("not used")
        override fun markRead(id: String) = error("not used")
        override fun setNoteId(id: String, noteId: String) = error("not used")
        override fun keepOriginal(id: String, revision: String, originSha256: String) = error("not used")
        override fun downloadRevision(id: String, revision: String, sink: OutputStream) = error("not used")
    }
}
