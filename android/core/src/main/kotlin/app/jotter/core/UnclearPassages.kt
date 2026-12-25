package app.jotter.core

/** A passage of a transcript with a mark for an unclear word, and the words that stay once it is accepted. */
data class UnclearPassage(val start: Int, val end: Int, val keep: String)

/**
 * Finds the marked passages of a transcript that a tap accepts: "Monday (“Mundy”?)" becomes "Monday". The text does not say
 * where a correction begins, or whether there is one at all, so the words before the mark count as one only when they resemble
 * what was heard; otherwise the mark alone is the passage and the heard word stays. Same rules as the desktop app
 * (Jotter.Core UnclearPassages).
 */
object UnclearPassages {
    // With any quotation marks; or the form without brackets some older transcripts have.
    private val mark = Regex("""\(["„“”«»'‘’‚]([^()\n]+?)["“”«»'‘’]\?\)|(?<!\()["„“]([^()"„“”\n]+)["“”]\?(?!\))""")

    private const val MOST_WORDS = 4

    fun find(text: String): List<UnclearPassage> {
        val found = mutableListOf<UnclearPassage>()
        var from = 0   // a correction never reaches into the passage before
        for (m in mark.findAll(text)) {
            val bracketed = m.groups[1] != null
            val heard = (m.groups[1] ?: m.groups[2])!!.value.trim()
            if (heard.isEmpty()) continue
            val at = m.range.first
            val end = m.range.last + 1
            val start = correctionStart(text, from, at, heard)
            // Without brackets it may just as well be a question that ends with a quotation: only a mark behind a correction.
            if (start < 0 && !bracketed) continue
            found += if (start < 0) UnclearPassage(at, end, heard) else UnclearPassage(start, end, text.substring(start, at).trimEnd())
            from = end
        }
        return found
    }

    /** Where the correction before the mark at [mark] begins, or -1 when the words there are none. */
    private fun correctionStart(text: String, from: Int, mark: Int, heard: String): Int {
        var end = mark
        if (end > from && text[end - 1] == ' ') end--
        val wanted = letters(heard)
        if (wanted.length < 2) return -1
        var best = -1
        var bestShare = 1.0
        var pos = end
        for (words in 0 until MOST_WORDS) {
            var start = pos
            while (start > from && !text[start - 1].isWhitespace()) start--
            // Punctuation behind a word, except the hyphens and dots inside it, separates it from the mark.
            if (start == pos || !text[pos - 1].isLetterOrDigit()) break
            val candidate = letters(text.substring(start, end))
            val longer = maxOf(candidate.length, wanted.length)
            val distance = distance(candidate, wanted)
            // Of two letters all must be right, of three one may differ, of longer words half.
            val close = when (wanted.length) { 2 -> distance == 0; 3 -> distance <= 1; else -> distance * 2 <= longer }
            val share = distance.toDouble() / longer
            if (close && share < bestShare) { best = start; bestShare = share }
            if (start == from || text[start - 1] != ' ') break
            pos = start - 1
        }
        if (best < 0) return -1
        while (!text[best].isLetterOrDigit()) best++   // an opening quotation mark or bracket stays outside
        return best
    }

    private fun letters(s: String) = s.filter { it.isLetterOrDigit() }.lowercase()

    /** How many letters have to be changed, added or removed to turn one word into the other. */
    private fun distance(a: String, b: String): Int {
        val row = IntArray(b.length + 1) { it }   // one row at a time
        for (i in 1..a.length) {
            var diagonal = row[0]++
            for (j in 1..b.length) {
                val above = row[j]
                row[j] = minOf(minOf(above, row[j - 1]) + 1, diagonal + if (a[i - 1] == b[j - 1]) 0 else 1)
                diagonal = above
            }
        }
        return row[b.length]
    }
}
