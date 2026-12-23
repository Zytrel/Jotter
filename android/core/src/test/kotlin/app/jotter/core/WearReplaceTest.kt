package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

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
}
