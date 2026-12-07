package app.jotter.core

import java.time.LocalDateTime
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith

class WearHeaderTest {
    private val good = """{"v":1,"id":"3f2b7c0e-6c1f-4f2e-9a43-1f0f7d3b5a10","startedAt":"2026-12-07T06:15:30+01:00","durationMs":48210,"ext":"m4a","size":412345,"source":"wear"}"""

    @Test fun parsesProtocolExample() {
        val h = WearHeader.parse(good)
        assertEquals(412345, h.size)
        assertEquals("m4a", h.ext)
        assertEquals(LocalDateTime.of(2026, 12, 7, 6, 15, 30), h.localStart)
    }

    @Test fun rejectsUnknownVersionAndBadSize() {
        assertFailsWith<IllegalArgumentException> { WearHeader.parse(good.replace("\"v\":1", "\"v\":2")) }
        assertFailsWith<IllegalArgumentException> { WearHeader.parse(good.replace("412345", "0")) }
        assertFailsWith<IllegalArgumentException> { WearHeader.parse(good.replace("m4a", "../x")) }
        assertFailsWith<IllegalArgumentException> { WearHeader.parse("nope") }
    }

    @Test fun placeholderNamesAreUnique() {
        val t = LocalDateTime.of(2026, 12, 7, 6, 15)
        assertEquals("Recording 2026-12-07 06-15", WearHeader.placeholderName(t, emptyList()))
        assertEquals("Recording 2026-12-07 06-15 (2)", WearHeader.placeholderName(t, listOf("recording 2026-12-07 06-15")))
    }
}
