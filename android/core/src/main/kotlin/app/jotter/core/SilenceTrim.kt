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
    private const val WORD_SPAN = 5       // a short word on its own ("Yes.") counts as well: within half a second ...
    private const val WORD_WINDOWS = 12   // ... 240 ms of sound: the press of the record button rings for up to about 0.2 s
    private const val LOUD_FLOOR = 0.03f  // quieter than this share of the loud blocks is never speech
    private const val SHORT_KEEP_WINDOWS = 50 // keeping less than a third of a recording takes 1 s of sound in that part

    /**
     * The part to keep, in seconds, from the loudness (RMS) of consecutive [WINDOW]-long windows; null when there is nothing
     * worth cutting (less than [minRemoved] seconds in total), the recording is silent, or the result would look wrong (less
     * than a third would stay, with less than a second of sound in it). The level of speech is taken from the
     * loud-but-not-loudest blocks (80th
     * percentile), so short clicks and bangs neither raise the bar nor count as speech themselves.
     * Every level is relative to the recording itself, so the result does not depend on how loud the recording is:
     * trimming before or after normalizing keeps the same part. (A fixed floor used to cut quiet endings of quiet recordings.)
     * When in doubt the sound stays: a single short word before or after a pause is kept, only what is as short as a click is not.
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
        // A block counts as loud from a quarter of the speech level. In a recording that is mostly silence the 80th percentile
        // is silence too: there, a block must also reach 3 % (about -30 dB) of the loud parts (95th percentile).
        val threshold = max(sorted[(blocks * 0.95).toInt()] * LOUD_FLOOR, speech * 0.25f)

        // Loud windows before each window, to count the sound in a stretch of blocks.
        val loud = IntArray(blocks * BLOCK_WINDOWS + 1)
        for (i in 0 until loud.size - 1) loud[i + 1] = loud[i] + (if (windowRms[i] >= threshold) 1 else 0)
        fun sound(from: Int, to: Int) = loud[to.coerceIn(0, blocks) * BLOCK_WINDOWS] - loud[from.coerceIn(0, blocks) * BLOCK_WINDOWS]

        fun active(b: Int) = b in 0 until blocks && level[b] >= threshold
        fun speechAt(b: Int): Boolean {
            var c = 0
            for (k in 0 until SPAN) if (active(b + k)) c++
            return c >= MIN_ACTIVE || sound(b, b + WORD_SPAN) >= WORD_WINDOWS
        }
        fun speechBefore(b: Int): Boolean {
            var c = 0
            for (k in 0 until SPAN) if (active(b - k)) c++
            return c >= MIN_ACTIVE || sound(b - WORD_SPAN + 1, b + 1) >= WORD_WINDOWS
        }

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
        // Keeping only a small part is right when somebody forgot to stop the recording, and wrong when all that stood out
        // was a bump: it needs a sentence worth of sound.
        if (end - start < length / 3 && sound(first, last + 1) < SHORT_KEEP_WINDOWS) return null
        return if (start + (length - end) < minRemoved) null else start to end
    }
}
