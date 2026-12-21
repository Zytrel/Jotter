package app.jotter.core

import kotlin.math.max
import kotlin.math.min

/** Where a recording's speech starts and ends, so silence at the start and end can be cut off (same rules as the Windows app). */
object SilenceTrim {
    /** Length of one loudness window in seconds. */
    const val WINDOW = 0.02

    private const val BLOCK_WINDOWS = 5   // 100 ms blocks
    private const val SPAN = 10           // speech needs at least MIN_ACTIVE loud blocks within one second ...
    private const val MIN_ACTIVE = 4      // ... so a click or two does not count as speech

    /**
     * The part to keep, in seconds, from the loudness (RMS) of consecutive [WINDOW]-long windows; null when there is nothing
     * worth cutting (less than [minRemoved] seconds in total), the recording is silent, or the result would look wrong (less
     * than a third of the recording would stay). The level of speech is taken from the loud-but-not-loudest blocks (80th
     * percentile), so short clicks and bangs neither raise the bar nor count as speech themselves.
     */
    fun range(windowRms: FloatArray, margin: Double = 0.35, minRemoved: Double = 0.6): Pair<Double, Double>? {
        val n = windowRms.size
        val blocks = n / BLOCK_WINDOWS
        if (blocks < SPAN) return null

        val level = FloatArray(blocks)
        for (b in 0 until blocks) {
            var sum = 0.0
            for (i in 0 until BLOCK_WINDOWS) sum += windowRms[b * BLOCK_WINDOWS + i]
            level[b] = (sum / BLOCK_WINDOWS).toFloat()
        }
        val sorted = level.copyOf()
        sorted.sort()
        val speech = sorted[(blocks * 0.8).toInt()]
        if (speech < 1e-4f) return null
        val threshold = max(0.002f, speech * 0.25f)

        fun active(b: Int) = b in 0 until blocks && level[b] >= threshold
        fun speechAt(b: Int): Boolean { var c = 0; for (k in 0 until SPAN) if (active(b + k)) c++; return c >= MIN_ACTIVE }
        fun speechBefore(b: Int): Boolean { var c = 0; for (k in 0 until SPAN) if (active(b - k)) c++; return c >= MIN_ACTIVE }

        var first = 0
        while (first < blocks && !speechAt(first)) first++
        if (first >= blocks) return null
        var last = blocks - 1
        while (last > first && !speechBefore(last)) last--
        // the first block of the run that counts as speech, and the last one
        while (first < last && !active(first)) first++
        while (last > first && !active(last)) last--

        val block = BLOCK_WINDOWS * WINDOW
        val length = n * WINDOW
        val start = max(0.0, first * block - margin)
        val end = min(length, (last + 1) * block + margin)
        if (end - start < length / 3) return null
        return if (start + (length - end) < minRemoved) null else start to end
    }
}
