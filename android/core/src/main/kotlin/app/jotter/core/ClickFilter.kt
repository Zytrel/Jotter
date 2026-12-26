package app.jotter.core

import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * Finds short, low thumps such as the press of the record button or a knock against the phone, so they can be turned down
 * before normalizing and trimming. Same rules and constants as ClickFilter in the Windows app: both apps must agree on
 * what counts as a thump. Speech is left alone: a thump must be short, far louder than its surroundings and low in pitch.
 * The pop of a microphone that is switched on is turned down as well ([microphoneStart]).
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
    /** Below this RMS (-80 dBFS) the microphone is not on yet. */
    const val SILENT = 1e-4f
    /** This long after it was switched on a microphone has settled. */
    const val START_LENGTH = 0.5

    /**
     * Gain per window (1 = untouched, null = no thump found). [rms] is the RMS of each [WINDOW] of all channels mixed,
     * [meanStep] the mean absolute difference between neighbouring samples in the same window, which rises with the pitch.
     */
    fun gains(rms: FloatArray, meanStep: FloatArray, sampleRate: Int): FloatArray? {
        val n = rms.size
        if (n == 0 || meanStep.size != n) return null
        val context = (CONTEXT / WINDOW).roundToInt()
        val maxWindows = (MAX_LENGTH / WINDOW).roundToInt()
        var gains: FloatArray? = microphoneStart(rms, meanStep, sampleRate)
        if (rms.none { it > MIN_LEVEL }) return gains   // nothing loud enough to be a thump
        val median = medians(rms, context)
        fun median(i: Int) = median[i]
        fun loud(i: Int) = rms[i] > MIN_LEVEL && rms[i] > EVENT_RATIO * median(i)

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

    /**
     * The pop of a microphone that is switched on, turned down to what is heard after it; null when the recording has none.
     * A watch delivers nothing at all for the first moment of a recording, then a low bump that swings out for up to half a
     * second. It is too quiet to be a thump by the rules above, but in a quiet recording it sounded as long as a short word, and
     * the silence before the first word was not trimmed. It counts when the recording starts with silence, the sound after it
     * has faded within [START_LENGTH], stands out by [EVENT_RATIO] and is low in pitch. A word spoken at once is higher, and
     * speech that goes on is the level it would be measured against: both stay as they are. Same as in the Windows app.
     */
    private fun microphoneStart(rms: FloatArray, meanStep: FloatArray, sampleRate: Int): FloatArray? {
        val n = rms.size
        val span = (START_LENGTH / WINDOW).roundToInt()
        val context = (CONTEXT / WINDOW).roundToInt()
        var on = 0
        while (on < n && rms[on] < SILENT) on++
        if (on == 0 || on + span + context > n) return null
        // What is heard once it has settled: the median of the quarter second after it.
        val after = rms.copyOfRange(on + span, on + span + context).also { it.sort() }
        val background = max(1e-5f, after[context / 2])
        var end = on + span
        while (end > on && rms[end - 1] <= 2 * background) end--
        var sumRms = 0.0
        var sumStep = 0.0
        var peak = 0f
        for (k in on until end) {
            if (rms[k] <= 2 * background) continue   // the pitch of what stands out, not of the noise in between
            sumRms += rms[k]; sumStep += meanStep[k]; peak = max(peak, rms[k])
        }
        if (peak < EVENT_RATIO * background || sumStep / sumRms * sampleRate / 5.66 >= MAX_FREQUENCY) return null
        val gains = FloatArray(n) { 1f }
        for (k in on until end) gains[k] = min(1f, background / max(rms[k], 1e-9f))
        return gains
    }

    /**
     * The median of the windows around each window ([context] each way, fewer at the edges), at least 1e-5. The surroundings are
     * kept sorted while they slide along: each step takes one value out and puts one in, instead of copying and sorting all of
     * them again for every window (same result, about ten times faster). Same as ClickFilter.Medians in the Windows app.
     */
    private fun medians(rms: FloatArray, context: Int): FloatArray {
        val n = rms.size
        val result = FloatArray(n)
        val sorted = FloatArray(min(n, 2 * context + 1))
        var count = 0
        fun insert(v: Float) {
            var at = java.util.Arrays.binarySearch(sorted, 0, count, v)
            if (at < 0) at = -at - 1
            System.arraycopy(sorted, at, sorted, at + 1, count - at)
            sorted[at] = v
            count++
        }
        fun remove(v: Float) {
            val at = java.util.Arrays.binarySearch(sorted, 0, count, v)   // equal values are the same value: any of them will do
            System.arraycopy(sorted, at + 1, sorted, at, count - at - 1)
            count--
        }
        for (j in 0..min(n - 1, context)) insert(rms[j])
        for (i in 0 until n) {
            if (i > 0) {
                if (i - context - 1 >= 0) remove(rms[i - context - 1])   // out first: the buffer holds one full window
                if (i + context <= n - 1) insert(rms[i + context])
            }
            result[i] = max(1e-5f, sorted[count / 2])
        }
        return result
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
