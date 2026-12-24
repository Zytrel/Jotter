package app.jotter.core

import java.time.LocalDateTime
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class WearHeaderTest {
    private val good = """{"v":1,"id":"3f2b7c0e-6c1f-4f2e-9a43-1f0f7d3b5a10","startedAt":"2026-12-07T06:15:30+01:00","durationMs":48210,"ext":"m4a","size":412345,"source":"wear"}"""

    @Test fun parsesProtocolExample() {
        val h = WearHeader.parse(good)
        assertEquals(412345, h.size)
        assertEquals("m4a", h.ext)
        assertEquals(LocalDateTime.of(2026, 12, 7, 6, 15, 30), h.localStart)
    }

    @Test fun aWatchThatDeletesAfterSyncSaysSo() {
        assertTrue(WearHeader.parse(good).keeps)   // an older watch app does not say
        assertTrue(WearHeader.parse(good.replace("}", ""","keeps":true}""")).keeps)
        assertFalse(WearHeader.parse(good.replace("}", ""","keeps":false}""")).keeps)
    }

    @Test fun rejectsUnknownVersionAndBadSize() {
        assertFailsWith<IllegalArgumentException> { WearHeader.parse(good.replace("\"v\":1", "\"v\":2")) }
        assertFailsWith<IllegalArgumentException> { WearHeader.parse(good.replace("412345", "0")) }
        assertFailsWith<IllegalArgumentException> { WearHeader.parse(good.replace("m4a", "../x")) }
        assertFailsWith<IllegalArgumentException> { WearHeader.parse("nope") }
    }

    @Test fun placeholderNamesAreUnique() {
        val t = LocalDateTime.of(2026, 12, 7, 6, 15)
        assertEquals("2026-12-07 0615", WearHeader.placeholderName(t, emptyList()))
        assertEquals("2026-12-07 0615 (2)", WearHeader.placeholderName(t, listOf("2026-12-07 0615")))
        assertEquals("2026-12-07 0615 (3)", WearHeader.placeholderName(t, listOf("2026-12-07 0615", "2026-12-07 0615 (2)")))
        assertEquals("2026-12-07 0615 (2)", WearHeader.placeholderName(t, listOf("2026-12-07 0615 - Title")))
    }
}
