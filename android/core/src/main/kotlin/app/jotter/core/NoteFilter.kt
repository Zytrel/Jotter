package app.jotter.core

/** The two filters above the note list ("Unread" and the star), same rules as in the Windows app. */
object NoteFilter {
    /**
     * With both filters on a note must be unread and starred. The open note beside the list ([open]) stays listed although it
     * was just read or lost its star, so it does not vanish under the finger.
     */
    fun shows(unread: Boolean, starred: Boolean, open: Boolean, unreadOnly: Boolean, starredOnly: Boolean): Boolean =
        open || ((!unreadOnly || unread) && (!starredOnly || starred))
}
