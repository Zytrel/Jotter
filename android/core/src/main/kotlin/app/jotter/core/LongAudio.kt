package app.jotter.core

/**
 * Where a long recording is cut into pieces for an online service that limits the size of one upload (Groq and OpenAI: 25 MB).
 * Each cut lies in the quietest moment near the end of a piece, so no word is split, lost or sent twice. Same rule as the
 * Windows app (Jotter.Core LongAudio).
 */
object LongAudio {
    /** The longest piece in seconds. */
    const val MAX_SECONDS = 600
    /** How far before the end of a piece the pause to cut in is looked for, in seconds. */
    const val SEARCH_SECONDS = 60
    private const val PAUSE_WINDOWS = 15   // 0.3 s: the quietest stretch of this length is the pause
    private const val MIN_TAIL_WINDOWS = 50   // 1 s: no cut leaves less than this as the last piece (a service refuses a scrap, or invents a phrase for it)

    /**
     * The windows (of [SilenceTrim.WINDOW] each) a recording is cut before, from its loudness per window; empty when it fits
     * into one piece of [maxWindows].
     */
    fun cuts(levels: FloatArray, maxWindows: Int, searchWindows: Int): List<Int> {
        val cuts = ArrayList<Int>()
        if (maxWindows < 2) return cuts
        val search = searchWindows.coerceIn(1, maxWindows - 1)
        val half = PAUSE_WINDOWS / 2
        var start = 0
        while (levels.size - start > maxWindows) {
            // A recording just over the limit is cut a little earlier, so the rest is still worth sending.
            val earliest = start + maxWindows - search
            val latest = maxOf(earliest, minOf(start + maxWindows, levels.size - MIN_TAIL_WINDOWS))
            var best = latest
            var quietest = Double.MAX_VALUE
            for (c in latest downTo earliest) {   // of equally quiet moments the latest
                var sum = 0.0
                for (i in maxOf(start, c - half) until minOf(levels.size, c - half + PAUSE_WINDOWS)) sum += levels[i]
                if (sum < quietest) { quietest = sum; best = c }
            }
            cuts.add(best)
            start = best
        }
        return cuts
    }

    /** The transcripts of the pieces as one text. A piece without speech comes back empty or as a note such as "[silence]": it adds nothing. */
    fun join(texts: List<String>): String = texts.map { Annotations.strip(it).trim() }.filter { it.isNotEmpty() }.joinToString(" ")
}
