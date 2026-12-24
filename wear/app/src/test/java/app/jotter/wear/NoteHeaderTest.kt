package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class NoteHeaderTest {
    @Test
    fun encodesOneJsonLine() {
        val header = NoteHeader("abc", "2026-12-07T09:02:11+01:00", 8420)
        val line = String(header.encode(1234, keeps = false), Charsets.UTF_8)
        assertEquals(
            """{"v":1,"id":"abc","startedAt":"2026-12-07T09:02:11+01:00","durationMs":8420,""" +
                """"ext":"m4a","size":1234,"source":"wear","keeps":false}""" + "\n",
            line,
        )
    }

    @Test
    fun escapesQuotes() {
        val json = NoteHeader("a\"b", "t", 1).toJson(1, keeps = true)
        assertTrue(json, json.contains("\"id\":\"a\\\"b\""))
    }
}
