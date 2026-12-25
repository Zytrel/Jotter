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

    @Test
    fun theRingRunsOutForwardsAndSoftly() {
        // The ring may be a little behind when the sound ends; the tip then covers the rest.
        for (from in listOf(0.02f, 0.7f, 1f)) {
            assertEquals(RingArc(0f, from, 1f), runningOut(from, 1f, 0f))
            var before = runningOut(from, 1f, 0f)
            for (step in 1..100) {
                val arc = runningOut(from, 1f, step / 100f)
                assertTrue("$from at $step: $before, $arc", arc.start >= before.start && arc.end >= before.end && arc.alpha <= before.alpha)
                assertTrue("$from at $step: $arc", arc.start <= arc.end && arc.end <= 1f)
                before = arc
            }
            assertEquals(0f, before.alpha, 0.001f)
        }
    }

    @Test
    fun aRingThatBrokeOffRunsOutWhereItStands() {
        for (step in 0..100) assertEquals(0.4f, runningOut(0.4f, 0.4f, step / 100f).end, 0f)
    }
}
