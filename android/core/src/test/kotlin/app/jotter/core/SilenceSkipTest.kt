package app.jotter.core

import org.junit.jupiter.api.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class SilenceSkipTest {
    @Test fun seekingAndSchedulingNearTheEndDoNotRevisitAllEarlierPauses() {
        var reads = 0
        val skips = object : AbstractList<IntRange>() {
            override val size = 100_000
            override fun get(index: Int): IntRange {
                reads++
                return index * 2000 until index * 2000 + 1000
            }
        }
        val start = 99_998 * 2000
        assertEquals(start + 1000, SilenceSkip.from(start + 999, skips))
        assertEquals(start + 1000, SilenceSkip.from(start + 1000, skips))
        assertEquals(start - 1, SilenceSkip.move(start + 1000, -1, skips))
        assertEquals(start + 1001, SilenceSkip.move(start + 500, 1, skips))
        assertEquals(start, SilenceSkip.nextStart(start - 1, skips))
        assertEquals(start + 2000, SilenceSkip.nextStart(start, skips))
        assertNull(SilenceSkip.nextStart(start + 2000, skips))
        assertTrue(reads in 1..150)
    }
}
