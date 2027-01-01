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
        if (levels.isEmpty()) return emptyList()
        val sorted = levels.copyOf().also { it.sort() }
        val loud = sorted[(sorted.size * 0.95).toInt()]
        if (loud <= 0f) return emptyList()
        // Above the background noise, but never more than a quarter of the loud parts.
        val threshold = maxOf(loud * 0.06f, minOf(sorted[sorted.size / 10] * 2.5f, loud * 0.25f))
        val pauses = mutableListOf<IntRange>()
        var quietFrom = -1   // where the current silence began
        var spoken = false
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
                if (spoken && quietFrom >= 0 && (i - quietFrom) * WINDOW_MS >= MIN_MS) pauses += quietFrom * WINDOW_MS until i * WINDOW_MS
                spoken = true
                quietFrom = -1
            } else if (quietFrom < 0) quietFrom = i
            i = end
        }
        return pauses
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
