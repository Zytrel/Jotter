package app.jotter.core

import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * Finds short, low thumps such as the press of the record button or a knock against the phone, so they can be turned down
 * before normalizing and trimming. Same rules and constants as ClickFilter in the Windows app: both apps must agree on
 * what counts as a thump. Speech is left alone: a thump must be short, far louder than its surroundings and low in pitch.
 */
object ClickFilter {
    /** Length of one analysis window in seconds. */
    const val WINDOW = 0.005
    /** Longest event that counts as a thump. */
    const val MAX_LENGTH = 0.12
    /** How far around an event its surroundings are measured, each way. */
    const val CONTEXT = 0.25
    /** A thump is at least this much louder (RMS) than the median of its surroundings (about 26 dB). */
    const val MIN_RATIO = 20.0
    /** A window this much above its surroundings belongs to the event (about 18 dB). */
    const val EVENT_RATIO = 8.0
    /** Only events above this RMS (about -34 dBFS) are touched. */
    const val MIN_LEVEL = 0.02f
    /** The estimated frequency of a thump stays below this; consonant bursts are far higher. */
    const val MAX_FREQUENCY = 350.0

    /**
     * Gain per window (1 = untouched, null = no thump found). [rms] is the RMS of each [WINDOW] of the first channel,
     * [meanStep] the mean absolute difference between neighbouring samples in the same window, which rises with the pitch.
     */
    fun gains(rms: FloatArray, meanStep: FloatArray, sampleRate: Int): FloatArray? {
        val n = rms.size
        if (n == 0 || meanStep.size != n) return null
        val context = (CONTEXT / WINDOW).roundToInt()
        val maxWindows = (MAX_LENGTH / WINDOW).roundToInt()
        val median = FloatArray(n)
        fun median(i: Int): Float {
            if (median[i] > 0) return median[i]
            val from = max(0, i - context)
            val to = min(n - 1, i + context)
            val scratch = rms.copyOfRange(from, to + 1)
            scratch.sort()
            median[i] = max(1e-5f, scratch[scratch.size / 2])
            return median[i]
        }
        fun loud(i: Int) = rms[i] > MIN_LEVEL && rms[i] > EVENT_RATIO * median(i)

        var gains: FloatArray? = null
        var i = 0
        while (i < n) {
            if (!loud(i)) { i++; continue }
            // The event: loud windows with gaps of at most two quiet windows (a thump can bounce).
            var end = i
            var j = i + 1
            while (j < n && j <= end + 3) { if (loud(j)) end = j; j++ }
            val length = end - i + 1
            if (length <= maxWindows) {
                var sumRms = 0.0
                var sumStep = 0.0
                var peak = 0f
                for (k in i..end) { sumRms += rms[k]; sumStep += meanStep[k]; peak = max(peak, rms[k]) }
                // A sine of frequency f has a mean step of about 5.66 f / sampleRate times its RMS.
                val frequency = if (sumRms > 0) sumStep / sumRms * sampleRate / 5.66 else 0.0
                val background = median(i)
                if (peak >= MIN_RATIO * background && frequency < MAX_FREQUENCY) {
                    // Its fading tail belongs to it as well, up to the length limit.
                    var last = end
                    while (last + 1 < n && last + 1 - i < maxWindows && rms[last + 1] > 2 * background) last++
                    val g = gains ?: FloatArray(n) { 1f }.also { gains = it }
                    for (k in i..last) g[k] = min(g[k], min(1f, background / max(rms[k], 1e-9f)))
                }
            }
            i = end + 1
        }
        return gains
    }

    /** The gain for one sample frame: linear between the centres of the windows, so a turned-down stretch fades in and out. */
    fun gainAt(gains: FloatArray, frame: Long, windowFrames: Int): Float {
        val position = (frame + 0.5) / windowFrames - 0.5
        if (position <= 0) return gains[0]
        val left = Math.floor(position).toInt()
        if (left >= gains.size - 1) return gains[gains.size - 1]
        val t = (position - left).toFloat()
        return gains[left] + (gains[left + 1] - gains[left]) * t
    }
}
