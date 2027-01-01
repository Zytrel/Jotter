package app.jotter.core

/**
 * "Skip silence during playback": which stretches of a recording the player leaves out, and how to move in it then. The file is
 * never changed (that is [SilenceTrim]). Same rules as in the Windows app (SilenceSkip.cs). All times in milliseconds.
 */
object SilenceSkip {
    /** This much of the silence is still heard after a sound, so that no word loses its end and sentences stay apart. */
    const val AFTER_SOUND_MS = 350
    /** And this much before the next one, for a soft beginning. */
    const val BEFORE_SOUND_MS = 250
    /** Less than this is not worth a jump. */
    const val MIN_MS = 1000

    private const val INAUDIBLE = 0.005f   // 46 dB below the loud parts nothing is missed
    private const val GAP = 2              // 60 ms of sound, with gaps of up to 40 ms in it, is something to hear
    private const val SOUND_WINDOWS = 3

    /**
     * The stretches to leave out, from the loudness per [Pauses.WINDOW_MS]; also at the start and the end. More careful than
     * [Pauses.find], which takes anything much quieter than the speech for silence: what stands out from the noise of its pause
     * (a whispered word, somebody further away) is heard. When in doubt the sound stays.
     */
    fun find(levels: FloatArray): List<IntRange> {
        val skips = mutableListOf<IntRange>()
        fun add(start: Int, end: Int) {
            val first = if (start == 0) 0 else start * Pauses.WINDOW_MS + AFTER_SOUND_MS
            val last = end * Pauses.WINDOW_MS - BEFORE_SOUND_MS
            if (last - first >= MIN_MS) skips += first until last
        }
        val (loud, threshold) = Pauses.limits(levels)
        for (quiet in Pauses.quiet(levels, threshold)) {
            val to = quiet.last + 1
            if ((to - quiet.first) * Pauses.WINDOW_MS < MIN_MS) continue
            val sorted = levels.copyOfRange(quiet.first, to).also { it.sort() }
            val limit = minOf(threshold, maxOf(loud * INAUDIBLE, sorted[sorted.size / 5] * 2))
            var silentFrom = quiet.first
            var i = quiet.first
            while (i < to) {
                if (levels[i] <= limit) { i++; continue }
                var sound = 0   // the sound that begins here
                var end = i
                var k = i
                while (k < to && k - end <= GAP) {
                    if (levels[k] > limit) { sound++; end = k + 1 }
                    k++
                }
                if (sound >= SOUND_WINDOWS) { add(silentFrom, i); silentFrom = end }
                i = end
            }
            add(silentFrom, to)
        }
        return skips
    }

    /** Where playback goes on from this position: behind the silence when it lies in one. */
    fun from(position: Int, skips: List<IntRange>): Int = skips.firstOrNull { position in it }?.let { it.last + 1 } ?: position

    /**
     * The position this much listening time later, or earlier when [by] is negative: what is left out does not count. Going back
     * by a fixed time would otherwise end in the silence before, and from there playback jumps ahead again. Not limited to the
     * recording.
     */
    fun move(position: Int, by: Int, skips: List<IntRange>): Int {
        var at = position
        var left = by
        if (by >= 0) {
            at = from(at, skips)
            for (s in skips) {
                if (s.first < at) continue
                if (at + left < s.first) break
                left -= s.first - at
                at = s.last + 1
            }
        } else for (s in skips.asReversed()) {
            if (s.first >= at) continue
            if (at + left > s.last) break
            left += maxOf(0, at - (s.last + 1))
            at = s.first
        }
        return at + left
    }
}
