package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.file.Files

class NoteStoreTest {
    @Test
    fun aSendTimeIsNotedWhileTheNoteIsQueued() {
        val dir = Files.createTempDirectory("notes").toFile()
        val meta = java.io.File(dir, "a.json").apply { writeText("""{"lastSentAt":0}""") }
        assertTrue(NoteStore.stampSent(meta, """{"lastSentAt":5}"""))
        assertEquals("""{"lastSentAt":5}""", meta.readText())
        assertEquals(listOf("a.json"), dir.list()!!.toList())   // nothing left beside it
        dir.deleteRecursively()
    }

    @Test
    fun aNoteThePhoneConfirmedDuringTheSendDoesNotComeBack() {
        val dir = Files.createTempDirectory("notes").toFile()
        val meta = java.io.File(dir, "a.json").apply { writeText("""{"lastSentAt":0}""") }
        meta.delete()   // the phone's confirmation arrived while the note was being sent
        assertFalse(NoteStore.stampSent(meta, """{"lastSentAt":5}"""))
        assertTrue(dir.list()!!.isEmpty())
        dir.deleteRecursively()
    }
}
