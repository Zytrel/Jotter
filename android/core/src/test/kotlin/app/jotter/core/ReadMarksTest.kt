package app.jotter.core

import java.io.InputStream
import java.io.OutputStream
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

private class MarkDrive : RemoteDrive {
    val files = linkedMapOf<String, RemoteFile>()
    fun put(name: String, read: Boolean = false): String {
        val id = "D${files.size + 1}"
        files[id] = RemoteFile(id, name, "text/plain", 1, "m", 1, 1, read)
        return id
    }
    override fun list(folderId: String) = files.values.toList()
    override fun download(id: String, sink: OutputStream) = error("not used")
    override fun create(folderId: String, name: String, mime: String, audio: AudioProps?, noteId: String?, edited: String?, recorded: String?, content: () -> InputStream): RemoteFile = error("not used")
    override fun updateContent(id: String, mime: String, audio: AudioProps?, edited: String?, content: () -> InputStream): RemoteFile = error("not used")
    override fun rename(id: String, name: String): RemoteFile = error("not used")
    override fun trash(id: String) = error("not used")
    override fun markRead(id: String) { files[id] = files.getValue(id).copy(read = true) }
    override fun setNoteId(id: String, noteId: String) = error("not used")
    override fun keepOriginal(id: String, revision: String, originSha256: String) = error("not used")
    override fun downloadRevision(id: String, revision: String, sink: OutputStream) = error("not used")
}

class ReadMarksTest {
    @Test fun opened_note_marks_all_its_files_and_is_reported() {
        val d = MarkDrive(); val a = d.put("n1.m4a"); val t = d.put("n1.txt"); val o = d.put("n2.m4a")
        val read = ReadMarks.sync(d, "f", listOf("n1", "gone"))
        assertEquals(setOf("n1"), read)
        assertTrue(d.files.getValue(a).read && d.files.getValue(t).read)
        assertFalse(d.files.getValue(o).read)
    }

    @Test fun another_device_learns_the_mark_and_adds_nothing() {
        val d = MarkDrive(); d.put("n1.m4a", read = true); val o = d.put("n2.m4a")
        assertEquals(setOf("n1"), ReadMarks.sync(d, "f", emptyList()))
        assertFalse(d.files.getValue(o).read)
    }

    @Test fun a_file_that_arrived_later_gets_the_mark_of_its_read_note() {
        val d = MarkDrive(); d.put("n1.m4a", read = true); val t = d.put("n1.txt")
        ReadMarks.sync(d, "f", emptyList())
        assertTrue(d.files.getValue(t).read)
    }
}
