package app.jotter.core

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.sin
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class AudioEditTest {
    private val rate = 16000

    private class Samples(override val sampleRate: Int, override val channels: Int, val data: ShortArray) : PcmSource {
        override fun open() = object : PcmReader {
            var pos = 0
            override fun read(buffer: ShortArray): Int {
                val n = minOf(buffer.size - buffer.size % channels, data.size - pos)
                data.copyInto(buffer, 0, pos, pos + n); pos += n
                return n
            }
            override fun close() {}
        }
    }

    /** Silence, a thump, silence, quiet speech-like tone, silence. */
    private fun recording(thump: Boolean = true): ShortArray {
        val s = FloatArray(rate * 6)
        for (i in s.indices) s[i] = ((i * 7919 % 101) - 50) / 50f * 0.0005f
        if (thump) for (i in 0 until (0.04 * rate).toInt()) s[(0.1 * rate).toInt() + i] += (0.7 * sin(2 * PI * 100 * i / rate)).toFloat()
        for (i in 0 until rate * 2) s[2 * rate + i] += (0.02 * sin(2 * PI * 1500 * i / rate)).toFloat()
        return ShortArray(s.size) { (s[it] * 32767).toInt().toShort() }
    }

    @Test fun levelsShowWhetherAnythingStandsOutFromTheNoise() {
        val noise = ShortArray(rate * 6) { ((it * 7919 % 101) - 50).toShort() }
        val levels = AudioAnalyzer.levels(Samples(rate, 1, noise))
        assertEquals(300, levels.size)
        assertEquals(false, PhantomText.hasSound(levels))
        assertTrue(PhantomText.hasSound(AudioAnalyzer.levels(Samples(rate, 1, recording(thump = false)))))
    }

    @Test fun flagsMatchTheDriveMarkOfTheWindowsApp() {
        assertEquals("NTD", AudioFlags(normalized = true, trimmed = true, declicked = true).letters)
        assertEquals("ND:ABCD", AudioFlags.mark(AudioFlags(normalized = true, declicked = true), "abcd"))
        assertNull(AudioFlags.mark(AudioFlags(), "abcd"))
        assertEquals(AudioFlags(trimmed = true, declicked = true), AudioFlags.parse("TD"))
    }

    @Test fun theThumpIsFoundAndNoLongerLimitsGainOrTrim() {
        val src = Samples(rate, 1, recording())
        val thumps = assertNotNull(AudioAnalyzer.findThumps(src))
        assertEquals(1, thumps.count)
        val raw = assertNotNull(AudioAnalyzer.analyze(src, null))
        val clean = assertNotNull(AudioAnalyzer.analyze(src, thumps))
        assertTrue(clean.gain > raw.gain, "the thump capped the gain: ${raw.gain} vs ${clean.gain}")
        val keep = assertNotNull(clean.keep)
        assertTrue(keep.first > 1.0 && keep.second < 5.0, "keep $keep")
    }

    @Test fun theLoudnessIsThatOfTheSpokenPartSoTrimmingBeforeOrAfterGivesTheSameVolume() {
        val data = recording(thump = false)
        val whole = assertNotNull(AudioAnalyzer.analyze(Samples(rate, 1, data), null))
        val keep = assertNotNull(whole.keep)
        val cut = data.copyOfRange((keep.first * rate).toInt(), (keep.second * rate).toInt())
        val trimmed = assertNotNull(AudioAnalyzer.analyze(Samples(rate, 1, cut), null))
        assertNull(trimmed.keep)
        // Normalizing first and trimming afterwards, or the other way round: the same gain (it used to differ by the silence).
        assertEquals(whole.gain, trimmed.gain, whole.gain * 0.02)
        assertEquals(whole.gain, whole.gainTrimmed, 1e-9)
        assertEquals(whole.gain, whole.gainFor(normalize = true, trimming = true), 1e-9)
        assertEquals(1.0, whole.gainFor(normalize = false, trimming = true), 0.0)
    }

    @Test fun aBangInTheSilenceLimitsTheGainOnlyWhileItStaysInTheRecording() {
        val raw = assertNotNull(AudioAnalyzer.analyze(Samples(rate, 1, recording()), null))
        assertNotNull(raw.keep)
        assertTrue(raw.gain < 1.5, "the bang is part of the file: ${raw.gain}")
        assertTrue(raw.gainTrimmed > 5, "cut off together with the silence it no longer counts: ${raw.gainTrimmed}")
        assertEquals(raw.gainTrimmed, raw.gainFor(normalize = true, trimming = true), 0.0)
        assertEquals(raw.gain, raw.gainFor(normalize = true, trimming = false), 0.0)
    }

    @Test fun theFilterTrimsAndAmplifies() {
        val input = ShortArray(rate * 2) { if (it % 2 == 0) 1000 else -1000 }
        val filter = AudioEditFilter(1, rate, null, 2.0, 0.5 to 1.5)
        val out = ShortArray(input.size)
        var written = 0
        val chunk = 4096
        var i = 0
        while (i < input.size) {
            val n = minOf(chunk, input.size - i)
            val part = input.copyOfRange(i, i + n)
            val buf = ShortArray(n)
            val w = filter.filter(part, n, buf)
            buf.copyInto(out, written, 0, w); written += w
            i += n
        }
        assertEquals(rate, written)
        assertTrue((0 until written).all { abs(out[it].toInt()) == 2000 })
    }
}
