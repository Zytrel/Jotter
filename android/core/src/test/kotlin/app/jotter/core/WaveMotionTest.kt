package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class WaveMotionTest {
    @Test fun withoutMovementTheBarsKeepTheirHeight() {
        for (level in listOf(0.06f, 0.12f, 0.5f, 1f)) for (i in 0 until 40) assertEquals(level, WaveMotion.level(level, i, 0.3f, 0f), 1e-6f)
    }

    @Test fun theWaveMovesFlatAndLoudBarsAlikeAndStaysInside() {
        for (level in listOf(0.06f, 0.12f, 0.5f, 1f)) {
            val heights = (0 until 100).map { WaveMotion.level(level, 7, it / 100f, 1f) }
            assertTrue(heights.min() >= level * 0.69f && heights.min() <= level)
            assertTrue(heights.max() - heights.min() > 0.09f, "level $level: ${heights.min()} … ${heights.max()}")
            assertTrue(heights.max() <= 1f)
        }
    }

    @Test fun sameNumbersAsTheWindowsApp() {
        assertEquals(1400, WaveMotion.PERIOD_MS)
        assertEquals(22f, WaveMotion.WAVELENGTH)
        // On a crest a bar keeps its height and gains a tenth of the full height.
        assertEquals(0.6f, WaveMotion.level(0.5f, 0, 0.75f, 1f), 1e-4f)
    }
}
