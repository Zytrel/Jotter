package app.jotter.core

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.sin
import kotlin.math.sqrt
import kotlin.random.Random
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** The cases of the Windows app's ClickFilterTests: both apps must find the same thumps. */
class ClickFilterTest {
    private val rate = 48000
    private val windowFrames = (rate * ClickFilter.WINDOW).toInt()

    private fun measure(samples: FloatArray): Pair<FloatArray, FloatArray> {
        val rms = ArrayList<Float>(); val steps = ArrayList<Float>()
        var previous = 0f
        var w = 0
        while (w + windowFrames <= samples.size) {
            var sum = 0.0; var step = 0.0
            for (i in w until w + windowFrames) { sum += samples[i] * samples[i]; step += abs(samples[i] - previous); previous = samples[i] }
            rms.add(sqrt(sum / windowFrames).toFloat()); steps.add((step / windowFrames).toFloat())
            w += windowFrames
        }
        return rms.toFloatArray() to steps.toFloatArray()
    }

    private fun add(s: FloatArray, from: Double, seconds: Double, frequency: Double, amplitude: Double) {
        val start = (from * rate).toInt(); val count = (seconds * rate).toInt()
        var i = 0
        while (i < count && start + i < s.size) { s[start + i] += (amplitude * sin(2 * PI * frequency * i / rate)).toFloat(); i++ }
    }

    private fun noise(seconds: Double, level: Double, seed: Int = 1): FloatArray {
        val random = Random(seed)
        return FloatArray((seconds * rate).toInt()) { ((random.nextDouble() * 2 - 1) * level).toFloat() }
    }

    private fun gains(s: FloatArray): FloatArray? { val (rms, steps) = measure(s); return ClickFilter.gains(rms, steps, rate) }

    @Test fun aLoudLowThumpInQuietSurroundingsIsTurnedDown() {
        val s = noise(3.0, 0.002)
        add(s, 0.06, 0.04, 120.0, 0.6)      // record button
        add(s, 1.5, 0.8, 1800.0, 0.05)      // speech-like sound later on
        val g = assertNotNull(gains(s))
        assertTrue(g[(0.08 / ClickFilter.WINDOW).toInt()] < 0.05f)
        for (i in (1.4 / ClickFilter.WINDOW).toInt() until g.size) assertEquals(1f, g[i])
    }

    @Test fun consonantsAndSyllablesAreLeftAlone() {
        val s = noise(3.0, 0.002)
        add(s, 0.5, 0.015, 4000.0, 0.3)     // short, high burst ("t")
        add(s, 1.0, 0.25, 180.0, 0.3)       // low, but a whole syllable long
        add(s, 2.0, 0.03, 200.0, 0.03)      // low and short, but not far above the surroundings
        assertNull(gains(s))
    }

    @Test fun aThumpDuringSpeechIsMeasuredAgainstTheSpeech() {
        val s = noise(3.0, 0.002)
        add(s, 0.5, 2.0, 1500.0, 0.03)      // speech
        add(s, 1.5, 0.03, 100.0, 0.2)       // a soft knock: under 20 times the speech level
        assertNull(gains(s))
        add(s, 1.5, 0.03, 100.0, 0.9)       // a hard knock: far above it
        assertNotNull(gains(s))
    }

    @Test fun theGainFadesBetweenWindowCentres() {
        val g = floatArrayOf(1f, 0f, 1f)
        assertEquals(1f, ClickFilter.gainAt(g, 0, 10))
        assertTrue(ClickFilter.gainAt(g, 14, 10) in 0f..0.1f)
        assertTrue(ClickFilter.gainAt(g, 9, 10) in 0.4f..0.6f)
        assertEquals(1f, ClickFilter.gainAt(g, 29, 10))
    }
}
