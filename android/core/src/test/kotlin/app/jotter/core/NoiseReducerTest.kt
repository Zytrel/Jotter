package app.jotter.core

import kotlin.math.PI
import kotlin.math.log10
import kotlin.math.min
import kotlin.math.sin
import kotlin.math.sqrt
import kotlin.random.Random
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class NoiseReducerTest {
    private class Sound(override val sampleRate: Int, override val channels: Int, val data: ShortArray) : PcmSource {
        override fun open() = object : PcmReader {
            var at = 0
            override fun read(buffer: ShortArray): Int {
                val n = min(buffer.size, data.size - at)
                data.copyInto(buffer, 0, at, at + n)
                at += n
                return n
            }
            override fun close() {}
        }
    }

    private fun all(source: PcmSource, chunk: Int = 1000): ShortArray {
        val result = ArrayList<Short>()
        source.open().use { reader ->
            val buf = ShortArray(chunk)
            while (true) {
                val n = reader.read(buf)
                if (n <= 0) break
                for (i in 0 until n) result += buf[i]
            }
        }
        return result.toShortArray()
    }

    private fun rms(data: ShortArray, from: Int, to: Int) = sqrt((from until to).sumOf { (data[it] / 32768.0).let { v -> v * v } } / (to - from))

    private fun db(ratio: Double) = 20 * log10(ratio)

    /** Four seconds of hiss with a tone from 1.5 s to 2.5 s. */
    private fun hissAndTone(rate: Int, channels: Int): ShortArray {
        val random = Random(1)
        return ShortArray(4 * rate * channels) {
            val t = (it / channels).toDouble() / rate
            val tone = if (t >= 1.5 && t < 2.5) 0.2 * sin(2 * PI * 440 * t) else 0.0
            ((tone + (random.nextDouble() - 0.5) * 0.02) * 32767).toInt().toShort()
        }
    }

    @Test fun turnsDownTheHissAndKeepsTheTone() {
        for (rate in listOf(16000, 48000)) {
            val dirty = hissAndTone(rate, 1)
            val clean = all(Denoised(Sound(rate, 1, dirty)))
            assertEquals(dirty.size, clean.size)
            assertTrue(db(rms(clean, 0, rate) / rms(dirty, 0, rate)) < -14, "hiss before the tone at $rate Hz")
            assertTrue(db(rms(clean, 3 * rate, 4 * rate) / rms(dirty, 3 * rate, 4 * rate)) < -14, "hiss after the tone at $rate Hz")
            val from = (1.7 * rate).toInt()
            val to = (2.3 * rate).toInt()
            assertTrue(db(rms(clean, from, to) / rms(dirty, from, to)) > -1, "tone at $rate Hz")
            // Not shifted in time: what is left differs from the dirty sound by little more than the hiss.
            val difference = ShortArray(dirty.size) { (dirty[it] - clean[it]).toShort() }
            assertTrue(rms(difference, from, to) < 0.02, "alignment at $rate Hz")
        }
    }

    @Test fun keepsChannelsAndLengthWithSmallReads() {
        val dirty = hissAndTone(16000, 2).copyOf(2 * 12345)
        assertEquals(dirty.size, all(Denoised(Sound(16000, 2, dirty)), chunk = 6).size)
    }

    @Test fun silenceStaysSilent() {
        assertTrue(all(Denoised(Sound(16000, 1, ShortArray(8000)))).let { it.size == 8000 && it.all { s -> s == 0.toShort() } })
    }
}
