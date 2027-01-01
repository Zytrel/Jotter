package app.jotter.core

/** Where nobody speaks for a while, for the waveform in the player and the paragraphs of a transcript. */
object Pauses {
    /** Length of one loudness window, as in [AudioAnalyzer.levels]. */
    const val WINDOW_MS = 20
    /** A silence shorter than this is a breath, not a pause. */
    const val MIN_MS = 1500
    private const val CLICK_WINDOWS = 5   // a sound shorter than 100 ms does not end a pause

    /** The pauses between speech, in milliseconds, from the loudness per [WINDOW_MS]; silence at the start and end is none. */
    fun find(levels: FloatArray): List<IntRange> {
        val (_, threshold) = limits(levels)
        return quiet(levels, threshold).filter { it.first > 0 && it.last + 1 < levels.size && it.count() * WINDOW_MS >= MIN_MS }
            .map { it.first * WINDOW_MS until (it.last + 1) * WINDOW_MS }
    }

    /** How loud the loud parts are, and up to which level nobody speaks; both 0 when there is no sound at all. */
    internal fun limits(levels: FloatArray): Pair<Float, Float> {
        if (levels.isEmpty()) return 0f to 0f
        val sorted = levels.copyOf().also { it.sort() }
        val loud = sorted[(sorted.size * 0.95).toInt()]
        // Above the background noise, but never more than a quarter of the loud parts.
        return if (loud <= 0f) 0f to 0f else loud to maxOf(loud * 0.06f, minOf(sorted[sorted.size / 10] * 2.5f, loud * 0.25f))
    }

    /** Every stretch without speech in windows, however short, also those at the start and end. */
    internal fun quiet(levels: FloatArray, threshold: Float): List<IntRange> {
        if (threshold <= 0f) return emptyList()
        val quiet = mutableListOf<IntRange>()
        var quietFrom = -1   // where the current silence began
        var i = 0
        while (i < levels.size) {
            if (levels[i] <= threshold) {
                if (quietFrom < 0) quietFrom = i
                i++
                continue
            }
            var end = i
            while (end < levels.size && levels[end] > threshold) end++
            if (end - i >= CLICK_WINDOWS) {
                if (quietFrom >= 0) quiet += quietFrom until i
                quietFrom = -1
            } else if (quietFrom < 0) quietFrom = i
            i = end
        }
        if (quietFrom >= 0) quiet += quietFrom until levels.size
        return quiet
    }

    /**
     * [text] with a new paragraph where a sentence was followed by one of the [pauses]; [words] are those the model heard in it,
     * with their times. A pause in the middle of a sentence stays as it is.
     */
    fun paragraphs(text: String, words: List<TimedWord>, pauses: List<IntRange>): String {
        if (pauses.isEmpty() || words.isEmpty()) return text
        val places = IntArray(words.size)
        var from = 0
        words.forEachIndexed { i, word ->
            val at = text.indexOf(word.word, from)
            places[i] = at
            if (at >= 0) from = at + word.word.length
        }
        // Walk the words once and append each stretch of text once, as in Pauses.cs.
        var next = 0
        var copied = 0
        val result = StringBuilder()
        for (middle in pauses.map { (it.first.toLong() + it.last) / 2 }.sorted()) {
            // Word times are rough: the first word from the middle of the pause on is the one after it.
            while (next < words.size && words[next].startMs < middle) next++
            if (next == words.size) break
            val at = places[next]
            if (at <= copied) continue
            var end = at
            while (end > 0 && text[end - 1].isWhitespace()) end--
            if (end <= copied || end == at || text[end - 1] !in ".!?…") continue
            result.append(text, copied, end).append("\n\n")
            copied = at
        }
        return if (copied == 0) text else result.append(text, copied, text.length).toString()
    }
}
