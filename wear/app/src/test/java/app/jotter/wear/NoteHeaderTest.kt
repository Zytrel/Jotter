package app.jotter.wear

import java.nio.ByteBuffer
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.Assert.assertTrue

class NoteHeaderTest {
    @Test
    fun encodesLengthPrefixedJson() {
        val header = NoteHeader("abc", "2026-12-07T09:02:11+01:00", 8420)
        val bytes = header.encode()
        val length = ByteBuffer.wrap(bytes, 0, 4).int
        assertEquals(bytes.size - 4, length)
        val json = String(bytes, 4, length, Charsets.UTF_8)
        assertEquals(
            """{"version":1,"id":"abc","recordedAt":"2026-12-07T09:02:11+01:00","durationMs":8420,""" +
                """"mimeType":"audio/mp4","extension":"m4a"}""",
            json,
        )
    }

    @Test
    fun escapesQuotes() {
        val json = NoteHeader("a\"b", "t", 1).toJson()
        assertTrue(json, json.contains("\"id\":\"a\\\"b\""))
    }
}
