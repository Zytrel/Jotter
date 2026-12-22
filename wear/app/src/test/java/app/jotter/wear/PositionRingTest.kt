package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.math.abs

class PositionRingTest {
    @Test
    fun theRingNeverRunsBackwards() {
        assertEquals(1f, ringSpeed(0f), 0f)
        assertEquals(0f, ringSpeed(-5_000f), 0f)
        assertEquals(2f, ringSpeed(5_000f), 0f)
    }

    @Test
    fun aLateStartIsEvenedOut() {
        // The sound starts 300 ms after the ring; asked every 200 ms as in the player.
        var ring = 0f
        var sound = -300f
        repeat(25) {
            val speed = ringSpeed(sound.coerceAtLeast(0f) - ring)
            ring += 200f * speed
            sound += 200f
        }
        assertTrue("off by ${ring - sound} ms", abs(ring - sound) < 20f)
    }
}
