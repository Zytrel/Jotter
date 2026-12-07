package app.jotter.data

import android.content.Context

/**
 * Remembers which notes were not opened yet (the green dot). The first time a folder is seen, every existing note counts as
 * read; notes that appear later are unread until opened. Port of the desktop UnreadTracker.
 */
class UnreadTracker(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_unread", Context.MODE_PRIVATE)

    fun isUnread(name: String) = name in prefs.getStringSet("unread", emptySet()).orEmpty()

    fun unreadCount() = prefs.getStringSet("unread", emptySet()).orEmpty().size

    /** Call with the names currently listed. */
    @Synchronized
    fun sync(folder: String, names: Collection<String>) {
        val first = prefs.getString("folder", null) != folder
        val known = if (first) mutableSetOf() else prefs.getStringSet("known", emptySet()).orEmpty().toMutableSet()
        val unread = if (first) mutableSetOf() else prefs.getStringSet("unread", emptySet()).orEmpty().toMutableSet()
        for (n in names) if (known.add(n) && !first) unread.add(n)
        known.retainAll(names.toSet())
        unread.retainAll(names.toSet())
        prefs.edit().putString("folder", folder).putStringSet("known", known).putStringSet("unread", unread).apply()
    }

    @Synchronized
    fun markRead(name: String) {
        val unread = prefs.getStringSet("unread", emptySet()).orEmpty().toMutableSet()
        if (unread.remove(name)) prefs.edit().putStringSet("unread", unread).apply()
    }

    /** A note the app renamed keeps its state. */
    @Synchronized
    fun rename(old: String, new: String) {
        for (key in listOf("known", "unread")) {
            val set = prefs.getStringSet(key, emptySet()).orEmpty().toMutableSet()
            if (set.remove(old)) { set.add(new); prefs.edit().putStringSet(key, set).apply() }
        }
    }
}
