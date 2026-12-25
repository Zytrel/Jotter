package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class WaveFadeTest {
    @Test fun theMiddleIsFullyVisibleAndTheEdgesStayFaintlyThere() {
        assertEquals(1f, WaveFade.opacity(0.5f))
        assertEquals(1f, WaveFade.opacity(0.5f - WaveFade.HOLD / 2 + 0.001f))
        assertEquals(WaveFade.EDGE, WaveFade.opacity(0f), 1e-6f)
        assertEquals(WaveFade.EDGE, WaveFade.opacity(1f), 1e-6f)
        assertEquals(WaveFade.EDGE, WaveFade.opacity(-0.2f), 1e-6f)
    }

    @Test fun itFadesEvenlyToBothSidesWithoutAStep() {
        var previous = WaveFade.opacity(0.5f)
        for (i in 1..500) {
            val below = WaveFade.opacity(0.5f + i / 1000f)
            assertEquals(below, WaveFade.opacity(0.5f - i / 1000f), 1e-4f)
            assertTrue(previous - below >= -1e-6f && previous - below < 0.01f, "step at $i")
            previous = below
        }
    }

    @Test fun sameNumbersAsTheWindowsApp() {
        assertEquals(0.12f, WaveFade.EDGE)
        assertEquals(0.15f, WaveFade.HOLD)
        assertEquals(17, WaveFade.stops.size)
        assertEquals(0f, WaveFade.stops.first().first)
        assertEquals(1f, WaveFade.stops.last().first)
        // Halfway between the held middle and the edge, half of the fade is done.
        assertEquals(0.56f, WaveFade.opacity(0.5f + (WaveFade.HOLD + (1 - WaveFade.HOLD) / 2) / 2), 1e-4f)
    }
}
