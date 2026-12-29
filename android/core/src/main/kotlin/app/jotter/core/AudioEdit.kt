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

/** What was done to a recording, as the letters of the Drive mark (fixed order): N normalized, T trimmed, D de-clicked, R noise removed (this app only). */
data class AudioFlags(val normalized: Boolean = false, val trimmed: Boolean = false, val declicked: Boolean = false, val denoised: Boolean = false) {
    val any get() = normalized || trimmed || declicked || denoised
    val letters get() = (if (normalized) "N" else "") + (if (trimmed) "T" else "") + (if (declicked) "D" else "") + (if (denoised) "R" else "")

    companion object {
        fun parse(letters: String) = AudioFlags('N' in letters, 'T' in letters, 'D' in letters, 'R' in letters)
        /** The Drive property value shared with the Windows app: the letters, a colon and the SHA-256 (hex, upper case) of the edited file. */
        fun mark(flags: AudioFlags, sha256: String): String? = if (flags.any) flags.letters + ":" + sha256.uppercase() else null
    }
}

/** The gain per [ClickFilter.WINDOW] that turns the thumps of a recording down. */
class ThumpGains(val gains: FloatArray, val windowFrames: Int, val count: Int)

/**
 * What a recording would need: the normalizing gain (1 = already even), the part to keep after trimming (null = nothing to cut),
 * the thumps found. [gainTrimmed] is the gain when the silence is cut off in the same edit: then only the peaks of the part
 * that stays limit it.
 */
data class AudioAnalysis(val gain: Double, val keep: Pair<Double, Double>?, val thumps: Int, val gainTrimmed: Double = gain) {
    /** The gain an edit applies: none unless it normalizes; [trimming] says whether it also cuts the silence off. */
    fun gainFor(normalize: Boolean, trimming: Boolean) = if (!normalize) 1.0 else if (trimming && keep != null) gainTrimmed else gain
}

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
                    var mixed = 0f   // all channels, so a thump counts wherever it is
                    for (c in 0 until channels) mixed += buf[i + c] / 32768f
                    val v = mixed / channels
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

    /** The loudness (RMS) of the loudest channel per [SilenceTrim.WINDOW], for [PhantomText.hasSound]. */
    fun levels(src: PcmSource): FloatArray {
        val channels = max(1, src.channels)
        val windowFrames = max(1, (src.sampleRate * SilenceTrim.WINDOW).toInt())
        val windows = ArrayList<Float>()
        val sums = DoubleArray(channels)
        var inWindow = 0
        val buf = ShortArray(CHUNK_FRAMES * channels)
        src.open().use { reader ->
            while (true) {
                val n = reader.read(buf)
                if (n <= 0) break
                var i = 0
                while (i + channels <= n) {
                    for (c in 0 until channels) { val v = buf[i + c] / 32768f; sums[c] += (v * v).toDouble() }
                    if (++inWindow == windowFrames) { windows.add(sqrt(sums.max() / inWindow).toFloat()); sums.fill(0.0); inWindow = 0 }
                    i += channels
                }
            }
        }
        return windows.toFloatArray()
    }

    /** Gain and part to keep, measured as they will be after the [thumps] are turned down; null when [cancelled] says so. */
    fun analyze(
        src: PcmSource, thumps: ThumpGains?, cancelled: () -> Boolean = { false }, maxGain: Double = Loudness.MAX_GAIN,
    ): AudioAnalysis? {
        val channels = max(1, src.channels)
        val windowFrames = max(1, (src.sampleRate * SilenceTrim.WINDOW).toInt())
        // Per window: the loudness of the loudest channel (for the trim), and the squares, sample count and peak of all channels (for the gain).
        val windows = ArrayList<Float>()
        val squares = ArrayList<Double>()
        val samples = ArrayList<Int>()
        val peaks = ArrayList<Float>()
        var allSum = 0.0
        var windowPeak = 0f
        val windowSums = DoubleArray(channels)
        var frame = 0L
        var inWindow = 0
        fun close() {
            windows.add(sqrt(windowSums.max() / inWindow).toFloat()); squares.add(allSum); samples.add(inWindow * channels); peaks.add(windowPeak)
            windowSums.fill(0.0); allSum = 0.0; windowPeak = 0f; inWindow = 0
        }
        val buf = ShortArray(CHUNK_FRAMES * channels)
        src.open().use { reader ->
            while (true) {
                val n = reader.read(buf)
                if (n <= 0) break
                if (cancelled()) return null
                var i = 0
                while (i + channels <= n) {
                    val g = if (thumps == null) 1f else ClickFilter.gainAt(thumps.gains, frame, thumps.windowFrames)
                    for (c in 0 until channels) {
                        val v = buf[i + c] / 32768f * g
                        allSum += v * v
                        windowSums[c] += (v * v).toDouble()
                        val a = abs(v)
                        if (a > windowPeak) windowPeak = a
                    }
                    if (++inWindow == windowFrames) close()
                    i += channels
                    frame++
                }
            }
        }
        if (inWindow > 0) close()
        val keep = SilenceTrim.range(windows.toFloatArray())
        val sq = squares.toDoubleArray()
        val counts = samples.toIntArray()
        val pk = peaks.toFloatArray()
        return AudioAnalysis(
            Loudness.speechGain(sq, counts, pk, keep, trimmed = false, maxGain), keep, thumps?.count ?: 0,
            gainTrimmed = Loudness.speechGain(sq, counts, pk, keep, trimmed = true, maxGain),
        )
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
