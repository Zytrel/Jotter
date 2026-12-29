package app.jotter.core

import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.floor
import kotlin.math.ln
import kotlin.math.log10
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin

/**
 * A recording with its steady background noise (hiss, hum, fans) turned down. The noise is learned from the recording itself:
 * per frequency, the level that is there even in its quieter moments. What stands clearly above it, such as speech, stays; the
 * rest is turned down by up to 20 dB. Noise that changes quickly (traffic, other voices) is hardly affected. Same length and
 * format as [source], processed while it is read.
 */
class Denoised(private val source: PcmSource, private val cancelled: () -> Boolean = { false }) : PcmSource {
    override val sampleRate get() = source.sampleRate
    override val channels get() = source.channels

    private val width = max(1, source.channels)
    private val size = Integer.highestOneBit(max(64, (source.sampleRate * 0.032).toInt()) - 1) * 2
    private val hop = size / 4
    private val bins = size / 2 + 1
    private val window = FloatArray(size) { sin(PI * it / size).toFloat() }
    private val fft = Fft(size)

    /** The power of the noise per channel and frequency. */
    private val noise: Array<FloatArray> by lazy { measure() }

    private fun measure(): Array<FloatArray> {
        val counts = Array(width) { Array(bins) { IntArray(BUCKETS) } }
        val frames = Array(width) { FloatArray(size) }
        val re = FloatArray(size)
        val im = FloatArray(size)
        val buf = ShortArray(CHUNK_FRAMES * width)
        var filled = 0
        source.open().use { reader ->
            while (!cancelled()) {
                val n = reader.read(buf)
                if (n <= 0) break
                var i = 0
                while (i + width <= n) {
                    for (c in 0 until width) frames[c][filled] = buf[i + c] / 32768f
                    i += width
                    if (++filled < size) continue
                    for (c in 0 until width) {
                        val frame = frames[c]
                        // Digital silence (a microphone that is not on yet) says nothing about the noise.
                        if (frame.any { it != 0f }) {
                            for (k in 0 until size) { re[k] = frame[k] * window[k]; im[k] = 0f }
                            fft.transform(re, im, inverse = false)
                            for (k in 0 until bins) counts[c][k][bucket(re[k] * re[k] + im[k] * im[k])]++
                        }
                        frame.copyInto(frame, 0, size / 2, size)
                    }
                    filled = size / 2
                }
            }
        }
        return Array(width) { c ->
            FloatArray(bins) { k ->
                val histogram = counts[c][k]
                val wanted = histogram.sum() * QUIET
                var seen = 0
                var b = 0
                while (b < BUCKETS - 1 && seen + histogram[b] <= wanted) seen += histogram[b++]
                // The power of noise is spread exponentially: this turns the level of the quiet share into its mean.
                (10.0.pow((b + 0.5) / PER_DECADE + LOWEST) / -ln(1 - QUIET)).toFloat()
            }
        }
    }

    private fun bucket(power: Float): Int =
        if (power <= 0f) 0 else floor((log10(power.toDouble()) - LOWEST) * PER_DECADE).toInt().coerceIn(0, BUCKETS - 1)

    override fun open(): PcmReader = object : PcmReader {
        private val floor = noise
        private val input = source.open()
        private val inBuf = ShortArray(CHUNK_FRAMES * width)
        private var inAt = 0
        private var inEnd = 0
        private var ended = false
        private var read = 0L
        private var written = 0L
        private val frames = Array(width) { FloatArray(size) }
        private val sum = Array(width) { FloatArray(size) }
        /** What was left of each frequency in the frame before: steadies the gain, so the rest of the noise does not warble. */
        private val clean = Array(width) { FloatArray(bins) }
        private val re = FloatArray(size)
        private val im = FloatArray(size)
        private val gains = FloatArray(bins)
        private val out = ShortArray(hop * width)
        private var outAt = 0
        private var outEnd = 0
        /** The first output frames lie before the start of the recording. */
        private var skip = size - hop

        override fun read(buffer: ShortArray): Int {
            var n = 0
            while (n + width <= buffer.size) {
                if (outAt == outEnd && !step()) break
                val take = min(outEnd - outAt, (buffer.size - n) / width * width)
                out.copyInto(buffer, n, outAt, outAt + take)
                n += take
                outAt += take
            }
            return n
        }

        /** Takes the next [hop] frames in and gives as many out; false at the end. */
        private fun step(): Boolean {
            if (ended && written >= read) return false
            for (frame in frames) frame.copyInto(frame, 0, hop, size)
            for (i in size - hop until size) {
                if (!ended && inAt == inEnd) {
                    val n = input.read(inBuf)
                    if (n <= 0) ended = true else { inAt = 0; inEnd = n / width * width }
                }
                if (ended) for (c in 0 until width) frames[c][i] = 0f
                else {
                    for (c in 0 until width) frames[c][i] = inBuf[inAt + c] / 32768f
                    inAt += width
                    read++
                }
            }
            for (c in 0 until width) process(c)
            outAt = 0
            outEnd = 0
            for (i in 0 until hop) {
                if (skip > 0) { skip--; continue }
                if (written >= read) break
                // The squared windows of four overlapping frames add up to 2.
                for (c in 0 until width) out[outEnd++] = (sum[c][i] * 0.5f * 32768f).roundToInt().coerceIn(-32768, 32767).toShort()
                written++
            }
            return true
        }

        private fun process(c: Int) {
            for (i in 0 until hop) sum[c][i] = 0f   // given out in the step before
            sum[c].copyInto(sum[c], 0, hop, size)
            sum[c].fill(0f, size - hop, size)
            for (i in 0 until size) { re[i] = frames[c][i] * window[i]; im[i] = 0f }
            fft.transform(re, im, inverse = false)
            for (k in 0 until bins) {
                val power = re[k] * re[k] + im[k] * im[k]
                val level = max(floor[c][k] * OVER, 1e-12f)
                val ratio = SMOOTH * clean[c][k] / level + (1 - SMOOTH) * max(power / level - 1, 0f)
                gains[k] = max(ratio / (1 + ratio), LEAST)
                clean[c][k] = gains[k] * gains[k] * power
            }
            for (k in 0 until bins) {
                val g = (gains[max(k - 1, 0)] + 2 * gains[k] + gains[min(k + 1, bins - 1)]) / 4
                re[k] *= g
                im[k] *= g
                if (k in 1 until size / 2) { re[size - k] *= g; im[size - k] *= g }
            }
            fft.transform(re, im, inverse = true)
            for (i in 0 until size) sum[c][i] += re[i] * window[i]
        }

        override fun close() = input.close()
    }

    /** Radix-2 transform of a fixed power-of-two [n]; the inverse divides by n. */
    private class Fft(private val n: Int) {
        private val cosines = FloatArray(n / 2) { cos(2 * PI * it / n).toFloat() }
        private val sines = FloatArray(n / 2) { sin(2 * PI * it / n).toFloat() }

        fun transform(re: FloatArray, im: FloatArray, inverse: Boolean) {
            var j = 0
            for (i in 1 until n) {
                var bit = n shr 1
                while (j and bit != 0) { j = j xor bit; bit = bit shr 1 }
                j = j or bit
                if (i < j) {
                    re[i] = re[j].also { re[j] = re[i] }
                    im[i] = im[j].also { im[j] = im[i] }
                }
            }
            val sign = if (inverse) 1f else -1f
            var length = 2
            while (length <= n) {
                val stride = n / length
                for (start in 0 until n step length) {
                    for (k in 0 until length / 2) {
                        val wr = cosines[k * stride]
                        val wi = sign * sines[k * stride]
                        val a = start + k
                        val b = a + length / 2
                        val tr = re[b] * wr - im[b] * wi
                        val ti = re[b] * wi + im[b] * wr
                        re[b] = re[a] - tr
                        im[b] = im[a] - ti
                        re[a] += tr
                        im[a] += ti
                    }
                }
                length *= 2
            }
            if (inverse) for (i in 0 until n) { re[i] /= n; im[i] /= n }
        }
    }

    private companion object {
        const val CHUNK_FRAMES = 4096
        /** The share of the quietest moments the noise level is read from. */
        const val QUIET = 0.2
        /** The noise counts a bit louder than measured, so its peaks go too. */
        const val OVER = 1.5f
        /** How much of the gain comes from the frame before. */
        const val SMOOTH = 0.98f
        /** The most a frequency is turned down (-20 dB); muting it completely sounds hollow. */
        const val LEAST = 0.1f
        const val LOWEST = -14.0
        const val PER_DECADE = 20
        const val BUCKETS = 440
    }
}
