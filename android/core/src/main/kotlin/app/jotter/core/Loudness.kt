package app.jotter.core

import kotlin.math.abs
import kotlin.math.min
import kotlin.math.sqrt

/** Loudness rules shared with the Windows app, so both normalize the same way. */
object Loudness {
    /** Gain that brings the RMS to about -20 dBFS while keeping peaks below -1 dBFS (max x10); 1 for silence or a change under 5 %. */
    fun computeGain(sumOfSquares: Double, peak: Float, sampleCount: Long): Double {
        if (sampleCount == 0L) return 1.0
        val rms = sqrt(sumOfSquares / sampleCount)
        if (rms < 1e-6 || peak < 1e-6) return 1.0
        val gain = min(min(0.1 / rms, 0.89 / peak), 10.0)
        return if (abs(gain - 1) < 0.05) 1.0 else gain
    }
}
