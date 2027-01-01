package app.jotter.core

/**
 * The field for an API key. A stored key is never shown, only that there is one, as [PLACEHOLDER], the same as in the
 * Windows app (ApiForm in Jotter.Desktop).
 */
object KeyField {
    const val PLACEHOLDER = "******"

    enum class State { None, Saved, Pending }

    fun atStart(saved: Boolean) = if (saved) PLACEHOLDER else ""

    /** Something else than the placeholder was typed: only that may be saved. */
    fun isNew(text: String) = text != PLACEHOLDER && clean(text).isNotEmpty()

    /**
     * The key in what was typed or pasted. The field shows only dots, so nobody sees what a keyboard or a copied message added:
     * blanks, line breaks and invisible characters are in no key and are left out.
     */
    fun clean(text: String): String = text.filterNot { it.isWhitespace() || it.isISOControl() || it.category == CharCategory.FORMAT }

    fun state(saved: Boolean, text: String) = if (isNew(text)) State.Pending else if (saved) State.Saved else State.None

    /**
     * What the field holds after an edit from [before] to [now]. The first edit of the placeholder removes it as a whole,
     * so that its asterisks never end up in a key: only what was typed or pasted stays, wherever the cursor was.
     */
    fun edited(before: String, now: String): String {
        if (now == PLACEHOLDER) return now
        if (before != PLACEHOLDER) return now.replace(PLACEHOLDER, "")   // a keyboard faster than the screen still sends it along
        val start = now.commonPrefixWith(before).length
        val end = now.drop(start).commonSuffixWith(before.drop(start)).length
        return now.substring(start, now.length - end)
    }
}
