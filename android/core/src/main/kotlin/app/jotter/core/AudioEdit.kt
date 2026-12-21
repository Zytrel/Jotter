package app.jotter.core

import java.io.Closeable
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt
import kotlin.math.sqrt

/** Decoded audio as interleaved 16-bit samples, read in chunks of whole frames. */
interface PcmSource {
    val sampleRate: Int
    val channels: Int
    fun open(): PcmReader
}

interface PcmReader : Closeable {
    /** Fills [buffer] with whole frames; returns the number of samples read, 0 or less at the end. */
    fun read(buffer: ShortArray): Int
}

/** What was done to a recording, as the letters of the Drive mark (fixed order): N normalized, T trimmed, D de-clicked. */
data class AudioFlags(val normalized: Boolean = false, val trimmed: Boolean = false, val declicked: Boolean = false) {
    val any get() = normalized || trimmed || declicked
    val letters get() = (if (normalized) "N" else "") + (if (trimmed) "T" else "") + (if (declicked) "D" else "")

    companion object {
        fun parse(letters: String) = AudioFlags('N' in letters, 'T' in letters, 'D' in letters)
        /** The Drive property value shared with the Windows app: the letters, a colon and the SHA-256 (hex, upper case) of the edited file. */
        fun mark(flags: AudioFlags, sha256: String): String? = if (flags.any) flags.letters + ":" + sha256.uppercase() else null
    }
}

/** The gain per [ClickFilter.WINDOW] that turns the thumps of a recording down. */
class ThumpGains(val gains: FloatArray, val windowFrames: Int, val count: Int)

/** What a recording would need: the normalizing gain (1 = already even), the part to keep after trimming (null = nothing to cut), the thumps found. */
data class AudioAnalysis(val gain: Double, val keep: Pair<Double, Double>?, val thumps: Int)

/** The measuring passes of the Windows app (AudioTools.Analyze): the same numbers decide what each action offers and does. */
object AudioAnalyzer {
    private const val CHUNK_FRAMES = 16384

    fun findThumps(src: PcmSource, cancelled: () -> Boolean = { false }): ThumpGains? {
        val channels = max(1, src.channels)
        val rate = src.sampleRate
        val windowFrames = max(1, (rate * ClickFilter.WINDOW).toInt())
        val rms = ArrayList<Float>()
        val steps = ArrayList<Float>()
        var sum = 0.0
        var step = 0.0
        var previous = 0f
        var inWindow = 0
        val buf = ShortArray(CHUNK_FRAMES * channels)
        src.open().use { reader ->
            while (true) {
                val n = reader.read(buf)
                if (n <= 0) break
                if (cancelled()) return null
                var i = 0
                while (i + channels <= n) {
                    val v = buf[i] / 32768f
                    sum += v * v
                    step += abs(v - previous)
                    previous = v
                    if (++inWindow == windowFrames) {
                        rms.add(sqrt(sum / inWindow).toFloat()); steps.add((step / inWindow).toFloat())
                        sum = 0.0; step = 0.0; inWindow = 0
                    }
                    i += channels
                }
            }
        }
        val gains = ClickFilter.gains(rms.toFloatArray(), steps.toFloatArray(), rate) ?: return null
        var count = 0
        for (i in gains.indices) if (gains[i] < 1 && (i == 0 || gains[i - 1] >= 1)) count++
        return ThumpGains(gains, windowFrames, count)
    }

    /** Gain and part to keep, measured as they will be after the [thumps] are turned down; null when [cancelled] says so. */
    fun analyze(src: PcmSource, thumps: ThumpGains?, cancelled: () -> Boolean = { false }): AudioAnalysis? {
        val channels = max(1, src.channels)
        val windowFrames = max(1, (src.sampleRate * SilenceTrim.WINDOW).toInt())
        val windows = ArrayList<Float>()
        var sum = 0.0
        var windowSum = 0.0
        var peak = 0f
        var count = 0L
        var frame = 0L
        var inWindow = 0
        val buf = ShortArray(CHUNK_FRAMES * channels)
        src.open().use { reader ->
            while (true) {
                val n = reader.read(buf)
                if (n <= 0) break
                if (cancelled()) return null
                count += n - n % channels
                var i = 0
                while (i + channels <= n) {
                    val g = if (thumps == null) 1f else ClickFilter.gainAt(thumps.gains, frame, thumps.windowFrames)
                    for (c in 0 until channels) {
                        val v = buf[i + c] / 32768f * g
                        sum += v * v
                        val a = abs(v)
                        if (a > peak) peak = a
                    }
                    val first = buf[i] / 32768f * g
                    windowSum += first * first
                    if (++inWindow == windowFrames) { windows.add(sqrt(windowSum / inWindow).toFloat()); windowSum = 0.0; inWindow = 0 }
                    i += channels
                    frame++
                }
            }
        }
        if (inWindow > 0) windows.add(sqrt(windowSum / inWindow).toFloat())
        return AudioAnalysis(Loudness.computeGain(sum, peak, count), SilenceTrim.range(windows.toFloatArray()), thumps?.count ?: 0)
    }
}

/**
 * What an edit does to the samples as they stream through, in the order of the Windows app: thumps turned down on the
 * original timeline, then the part outside [keep] cut off, then the gain.
 */
class AudioEditFilter(private val channels: Int, sampleRate: Int, private val thumps: ThumpGains?, private val gain: Double, keep: Pair<Double, Double>?) {
    private val keepFrom: Long = if (keep == null) 0 else (keep.first * sampleRate).toLong()
    private val keepTo: Long = if (keep == null) Long.MAX_VALUE else keepFrom + ((keep.second - keep.first) * sampleRate).toLong()
    private var frame = 0L

    /** Processes [count] samples of [input] into [output] (same size at most); returns the number of samples written. */
    fun filter(input: ShortArray, count: Int, output: ShortArray): Int {
        val ch = max(1, channels)
        var written = 0
        var i = 0
        while (i + ch <= count) {
            if (frame in keepFrom until keepTo) {
                val g = (if (thumps == null) 1f else ClickFilter.gainAt(thumps.gains, frame, thumps.windowFrames)) * gain.toFloat()
                for (c in 0 until ch) output[written++] = (input[i + c] * g).roundToInt().coerceIn(-32768, 32767).toShort()
            }
            frame++
            i += ch
        }
        return written
    }
}
