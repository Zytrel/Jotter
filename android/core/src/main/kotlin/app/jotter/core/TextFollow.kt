package app.jotter.core

/** A word of the speech model and when it begins in the recording. */
data class TimedWord(val startMs: Int, val word: String)

/** The model's tokens joined to words; a token that begins with a space (or "▁") starts a new word. */
fun timedWords(tokens: Array<String>, seconds: FloatArray, offsetMs: Int): List<TimedWord> {
    val words = mutableListOf<TimedWord>()
    val word = StringBuilder()
    var at = 0
    fun end() {
        if (word.isNotBlank()) words += TimedWord(at, word.toString().trim())
        word.clear()
    }
    tokens.forEachIndexed { i, token ->
        if (token.startsWith(" ") || token.startsWith("▁")) end()
        if (word.isEmpty()) at = offsetMs + ((seconds.getOrElse(i) { 0f }) * 1000).toInt()
        word.append(token.replace('▁', ' '))
    }
    end()
    return words
}

/**
 * Which passage of [text] is heard at a moment of the recording. With the model's [words] the passages start where their
 * first word was heard, also after the text was corrected here and there; without them the place is estimated from how far
 * into the text the passage begins.
 */
class TextFollow(text: String, words: List<TimedWord>, durationMs: Long) {
    /** Sentences, long ones cut after [MAX_WORDS] words; end exclusive. */
    val passages: List<IntRange>
    private val starts: IntArray

    init {
        val found = Regex("""\S+""").findAll(text).toList()
        val times = if (words.isEmpty()) found.map { (durationMs * it.range.first / maxOf(text.length, 1)).toInt() } else align(found.map { it.value }, words)
        val passages = mutableListOf<IntRange>()
        val starts = mutableListOf<Int>()
        var from = 0
        found.forEachIndexed { i, word ->
            if (i == found.lastIndex || word.value.last() in ".!?…" || i - from + 1 >= MAX_WORDS) {
                passages += found[from].range.first until word.range.last + 1
                starts += times[from]
                from = i + 1
            }
        }
        this.passages = passages
        this.starts = starts.toIntArray()
        // Keep the last matching passage even when the model supplied out-of-order timestamps (see TextFollow.cs).
        for (i in this.starts.lastIndex - 1 downTo 0) this.starts[i] = minOf(this.starts[i], this.starts[i + 1])
    }

    fun at(positionMs: Int): IntRange? {
        var lo = 0
        var hi = starts.size
        while (lo < hi) {
            val mid = (lo + hi) ushr 1
            if (starts[mid] <= positionMs) lo = mid + 1 else hi = mid
        }
        return passages.getOrNull(maxOf(lo - 1, 0))
    }

    private fun align(text: List<String>, heard: List<TimedWord>): List<Int> {
        fun key(word: String) = word.lowercase().filter { it.isLetterOrDigit() }
        val keys = heard.map { key(it.word) }
        val times = IntArray(text.size) { -1 }
        var next = 0
        text.forEachIndexed { i, word ->
            val wanted = key(word)
            // Only a little ahead: a word that was typed in must not pull the rest of the text far away.
            val found = (next until minOf(next + LOOK_AHEAD, keys.size)).firstOrNull { keys[it] == wanted }
            if (found != null) {
                times[i] = heard[found].startMs
                next = found + 1
            }
        }
        var last = heard.firstOrNull()?.startMs ?: 0
        return times.map { if (it >= 0) it.also { t -> last = t } else last }
    }

    private companion object {
        const val MAX_WORDS = 24
        const val LOOK_AHEAD = 30
    }
}
