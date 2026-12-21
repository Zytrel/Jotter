package app.jotter.core

import java.text.Normalizer

/**
 * Search filter for the note list, same rules as NoteSearch in the Windows app: every word of the query must be found, in the
 * note's name or (when given) in its transcript; case and accents do not matter ("munze" finds "Münze").
 */
object NoteSearch {
    private val spaces = Regex("""\s+""")
    private val marks = Regex("""\p{Mn}+""")

    /** The words of a search query; empty when there is nothing to filter by. */
    fun terms(query: String?): List<String> = query.orEmpty().trim().split(spaces).filter { it.isNotEmpty() }.map(::fold)

    /** True when every term is found in [name] or in the transcript, which is read only when a term is not in the name. */
    fun matches(name: String, terms: List<String>, transcript: () -> String? = { null }): Boolean {
        if (terms.isEmpty()) return true
        val folded = fold(name)
        var text: String? = null
        var loaded = false
        for (term in terms) {
            if (term in folded) continue
            if (!loaded) { text = transcript()?.let(::fold); loaded = true }
            if (text == null || term !in text) return false
        }
        return true
    }

    private fun fold(s: String) = Normalizer.normalize(s, Normalizer.Form.NFD).replace(marks, "").lowercase()
}
