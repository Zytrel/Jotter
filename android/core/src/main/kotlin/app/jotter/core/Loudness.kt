package app.jotter.core

import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.min
import kotlin.math.sqrt

/** Loudness rules shared with the Windows app, so both normalize the same way. */
object Loudness {
    const val MAX_GAIN = 10.0
    /** A recording without its noise can be turned up further (+30 dB): there is no hiss that would come up with it. */
    const val MAX_GAIN_DENOISED = 31.6

    /** Gain that brings the RMS to about -20 dBFS while keeping peaks below -1 dBFS (at most [maxGain]); 1 for silence or a change under 5 %. */
    fun computeGain(sumOfSquares: Double, peak: Float, sampleCount: Long, maxGain: Double = MAX_GAIN): Double {
        if (sampleCount == 0L) return 1.0
        val rms = sqrt(sumOfSquares / sampleCount)
        if (rms < 1e-6 || peak < 1e-6) return 1.0
        val gain = min(min(0.1 / rms, 0.89 / peak), maxGain)
        return if (abs(gain - 1) < 0.05) 1.0 else gain
    }

    /**
     * The normalizing gain of a recording measured per [SilenceTrim.WINDOW]: the sum of squares, the number of samples and the
     * peak of each window (all channels). The loudness is that of the spoken part ([keep], as [SilenceTrim.range] found it; the
     * whole recording when null): silence at the start and end does not count, so a recording gets the same volume whether it
     * is normalized before or after it is trimmed, and on whichever device. The peaks of the whole recording limit the gain,
     * unless the silence is cut off in the same edit ([trimmed]).
     */
    fun speechGain(
        squares: DoubleArray, samples: IntArray, peaks: FloatArray, keep: Pair<Double, Double>?, trimmed: Boolean,
        maxGain: Double = MAX_GAIN,
    ): Double {
        val n = squares.size
        var from = 0
        var to = n
        if (keep != null) {
            from = (keep.first / SilenceTrim.WINDOW).toInt().coerceIn(0, n)
            to = ceil(keep.second / SilenceTrim.WINDOW).toInt().coerceIn(from, n)
        }
        var sum = 0.0
        var count = 0L
        var peak = 0f
        for (i in from until to) { sum += squares[i]; count += samples[i] }
        for (i in (if (trimmed) from else 0) until (if (trimmed) to else n)) if (peaks[i] > peak) peak = peaks[i]
        return computeGain(sum, peak, count, maxGain)
    }
}
