package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals

class AudioMarkTest {
    @Test fun onlyMarksForTheCurrentRecordingAreShown() {
        val hash = "ab".repeat(32)
        for (flags in listOf("N", "T", "NT", "D", "ND", "TD", "NTD")) {
            assertEquals(flags, DriveApi.audioMark("$flags:${hash.uppercase()}", hash))
        }
        assertEquals("", DriveApi.audioMark("NT:$hash", "cd".repeat(32)))
        assertEquals("", DriveApi.audioMark(null, hash))
        assertEquals("", DriveApi.audioMark("T:", ""))
        assertEquals("", DriveApi.audioMark("unknown:$hash", hash))
        assertEquals("", DriveApi.audioMark("DN:$hash", hash))
    }
}
