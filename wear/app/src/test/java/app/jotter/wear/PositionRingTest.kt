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

    @Test
    fun theCometRunsIntoTheRingWithoutAJump() {
        for (tip in listOf(0.05f, 0.5f, 0.74f, 0.76f, 0.99f, 7.3f)) for (part in listOf(0f, 0.01f, 0.4f)) {
            val from = RingArc(tip - 0.22f, tip, 0.8f)
            val landing = Landing(from)
            assertTrue("${landing.durationMs}", landing.durationMs in 800f..1_600f)
            var before = landing.at(0f, 0f)
            assertEquals(from.start, before.start, 0.0001f)
            assertEquals(from.end, before.end, 0.0001f)
            for (step in 1..100) {
                val time = step / 100f
                val arc = landing.at(time, part * time)   // the playback runs on meanwhile
                assertTrue("$tip, $part at $step: $before, $arc", arc.end >= before.end - 0.0001f && arc.end - before.end < 0.04f)
                assertTrue("$tip, $part at $step: $arc", arc.start <= arc.end + 0.0001f)
                before = arc
            }
            // At the top and as long as the ring.
            assertEquals(0f, before.start - Math.round(before.start), 0.0001f)
            assertEquals(part, before.end - before.start, 0.0001f)
            assertEquals(1f, before.alpha, 0f)
        }
    }
}
