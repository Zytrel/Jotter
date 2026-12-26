package app.jotter.core

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.exp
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

    /** A watch: nothing at all at first, then the low bump of its microphone, swinging out for a good third of a second. */
    private fun watchStart(): FloatArray {
        val s = noise(3.0, 0.00003)
        val from = (0.145 * rate).toInt()
        s.fill(0f, 0, from)
        for (i in 0 until (0.4 * rate).toInt())
            s[from + i] += (0.012 * exp(-i / (0.08 * rate)) * sin(2 * PI * 40 * i / rate)).toFloat()
        return s
    }

    @Test fun thePopOfAMicrophoneThatIsSwitchedOnIsTurnedDown() {
        val s = watchStart()
        add(s, 2.0, 0.8, 1800.0, 0.004)     // quiet speech, far below the level of a thump
        val g = assertNotNull(gains(s))
        assertTrue(g[(0.16 / ClickFilter.WINDOW).toInt()] < 0.1f)
        for (i in 0 until (0.14 / ClickFilter.WINDOW).toInt()) assertEquals(1f, g[i])
        for (i in (0.65 / ClickFilter.WINDOW).toInt() until g.size) assertEquals(1f, g[i])
        // What is left of it is as loud as the noise after it: nothing a silence trim would take for a word.
        val (rms, _) = measure(s)
        for (i in 0 until (0.65 / ClickFilter.WINDOW).toInt()) assertTrue(rms[i] * g[i] < 0.00005f, "window $i")
    }

    @Test fun aWordSpokenAsTheRecordingStartsIsLeftAlone() {
        val word = noise(3.0, 0.0003)
        word.fill(0f, 0, (0.145 * rate).toInt())
        add(word, 0.16, 0.3, 900.0, 0.01)   // "Yes." at once, then a pause
        assertNull(gains(word))

        val talk = watchStart()
        add(talk, 0.3, 2.5, 1500.0, 0.01)   // talking from the start: the pop is no louder than the speech
        assertNull(gains(talk))

        val running = noise(3.0, 0.0003)    // no silence at the start: the microphone was on already
        add(running, 0.145, 0.3, 40.0, 0.012)
        assertNull(gains(running))
    }

    @Test fun theGainFadesBetweenWindowCentres() {
        val g = floatArrayOf(1f, 0f, 1f)
        assertEquals(1f, ClickFilter.gainAt(g, 0, 10))
        assertTrue(ClickFilter.gainAt(g, 14, 10) in 0f..0.1f)
        assertTrue(ClickFilter.gainAt(g, 9, 10) in 0.4f..0.6f)
        assertEquals(1f, ClickFilter.gainAt(g, 29, 10))
    }

    /** The filter as it was before the sliding median: the surroundings copied and sorted again for every window. */
    private fun reference(rms: FloatArray, meanStep: FloatArray, sampleRate: Int): FloatArray? {
        val n = rms.size
        val context = Math.round(ClickFilter.CONTEXT / ClickFilter.WINDOW).toInt()
        val maxWindows = Math.round(ClickFilter.MAX_LENGTH / ClickFilter.WINDOW).toInt()
        val median = FloatArray(n)
        fun median(i: Int): Float {
            if (median[i] > 0) return median[i]
            val scratch = rms.copyOfRange(maxOf(0, i - context), minOf(n - 1, i + context) + 1)
            scratch.sort()
            median[i] = maxOf(1e-5f, scratch[scratch.size / 2])
            return median[i]
        }
        fun loud(i: Int) = rms[i] > ClickFilter.MIN_LEVEL && rms[i] > ClickFilter.EVENT_RATIO * median(i)
        var gains: FloatArray? = null
        var i = 0
        while (i < n) {
            if (!loud(i)) { i++; continue }
            var end = i
            var j = i + 1
            while (j < n && j <= end + 3) { if (loud(j)) end = j; j++ }
            if (end - i + 1 <= maxWindows) {
                var sumRms = 0.0; var sumStep = 0.0; var peak = 0f
                for (k in i..end) { sumRms += rms[k]; sumStep += meanStep[k]; peak = maxOf(peak, rms[k]) }
                val frequency = if (sumRms > 0) sumStep / sumRms * sampleRate / 5.66 else 0.0
                val background = median(i)
                if (peak >= ClickFilter.MIN_RATIO * background && frequency < ClickFilter.MAX_FREQUENCY) {
                    var last = end
                    while (last + 1 < n && last + 1 - i < maxWindows && rms[last + 1] > 2 * background) last++
                    val g = gains ?: FloatArray(n) { 1f }.also { gains = it }
                    for (k in i..last) g[k] = minOf(g[k], minOf(1f, background / maxOf(rms[k], 1e-9f)))
                }
            }
            i = end + 1
        }
        return gains
    }

    @Test fun theSlidingMedianGivesExactlyTheFormerResult() {
        for ((seed, windows) in listOf(1 to 5, 2 to 60, 3 to 2000, 4 to 20000)) {
            val random = Random(seed)
            val rms = FloatArray(windows)
            val steps = FloatArray(windows)
            for (i in 0 until windows) {
                // Quiet stretches, speech, repeated values and loud low thumps, so that every branch is taken.
                val r = random.nextDouble()
                rms[i] = when {
                    r < 0.3 -> 0.001f
                    r < 0.4 -> 0.05f
                    r < 0.97 -> (0.01 + random.nextDouble() * 0.1).toFloat()
                    else -> (0.5 + random.nextDouble() * 0.4).toFloat()
                }
                steps[i] = rms[i] * (if (random.nextDouble() < 0.5) 0.02f else 0.5f)
            }
            val expected = reference(rms, steps, rate)
            val actual = ClickFilter.gains(rms, steps, rate)
            assertTrue(expected.contentEquals(actual), "seed $seed, $windows windows")
            if (windows >= 2000) assertNotNull(actual)
        }
    }
}

