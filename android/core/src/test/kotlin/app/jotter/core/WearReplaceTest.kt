package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class WearReplaceTest {
    private val sha = "a".repeat(64)

    @Test
    fun headerIsOneJsonLine() = assertEquals(
        """{"v":1,"id":"abc","size":3,"sha256":"$sha","durationMs":5}""", WearReplace.header("abc", 3, sha, 5),
    )

    @Test
    fun replacedPayload() {
        assertEquals("abc" to sha, WearReplace.parseReplaced("abc $sha"))
        assertNull(WearReplace.parseReplaced("abc"))
        assertNull(WearReplace.parseReplaced("abc nonsense"))
    }

    @Test
    fun textPayloadIsEscapedAndCut() {
        assertEquals("""{"v":1,"id":"abc","title":"Say \"hi\"","text":"a\nb"}""", WearReplace.textPayload("abc", "Say \"hi\"", "a\nb"))
        assertTrue(WearReplace.textPayload("abc", "", "x".repeat(50_000)).length < 31_000)
        // For a watch that lists everything: when the recording was made and how long it is.
        assertEquals(
            """{"v":1,"id":"abc","title":"T","text":"x","startedAt":"2026-12-24T09:02:00+01:00","durationMs":4000}""",
            WearReplace.textPayload("abc", "T", "x", "2026-12-24T09:02:00+01:00", 4000),
        )
        // A star is only said when it is set.
        assertEquals("""{"v":1,"id":"abc","title":"T","text":"x","star":true}""", WearReplace.textPayload("abc", "T", "x", starred = true))
    }
}
