package app.jotter.data

import android.content.Context

/**
 * Remembers which notes were not opened yet (the green dot). The first time a folder is seen, every existing note counts as
 * read; notes that appear later are unread until opened. Port of the desktop UnreadTracker.
 */
class UnreadTracker(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_unread", Context.MODE_PRIVATE)

    fun isUnread(name: String) = name in prefs.getStringSet("unread", emptySet()).orEmpty()

    /** Call with the names currently listed. */
    fun sync(folder: String, names: Collection<String>): Unit = synchronized(LOCK) {
        val first = prefs.getString("folder", null) != folder
        // A folder that cannot be read right now lists nothing. That forgets nothing: otherwise every note would count as new
        // at the next listing that works, and all of them would light up. (After the last note was deleted, the names that
        // stay behind do no harm.)
        if (names.isEmpty() && !first) return
        val known = if (first) mutableSetOf() else prefs.getStringSet("known", emptySet()).orEmpty().toMutableSet()
        val unread = if (first) mutableSetOf() else prefs.getStringSet("unread", emptySet()).orEmpty().toMutableSet()
        for (n in names) if (known.add(n) && !first) unread.add(n)
        known.retainAll(names.toSet())
        unread.retainAll(names.toSet())
        val opened = (if (first) emptySet() else prefs.getStringSet("opened", emptySet()).orEmpty()).intersect(names.toSet())
        prefs.edit().putString("folder", folder).putStringSet("known", known).putStringSet("unread", unread).putStringSet("opened", opened).apply()
    }

    /** Like [sync] for a look at the folder while a run may be renaming notes in it: new names light up, none is forgotten. */
    fun arrived(folder: String, names: Collection<String>): Unit = synchronized(LOCK) {
        if (prefs.getString("folder", null) != folder) return   // seen for the first time: that is for [sync]
        val known = prefs.getStringSet("known", emptySet()).orEmpty()
        val new = names.filter { it !in known }
        if (new.isEmpty()) return
        prefs.edit().putStringSet("known", known + new).putStringSet("unread", prefs.getStringSet("unread", emptySet()).orEmpty() + new).apply()
    }

    /** Returns true if the note was unread. */
    fun markRead(name: String): Boolean = synchronized(LOCK) {
        val unread = prefs.getStringSet("unread", emptySet()).orEmpty().toMutableSet()
        if (!unread.remove(name)) return false
        val opened = prefs.getStringSet("opened", emptySet()).orEmpty() + name
        prefs.edit().putStringSet("unread", unread).putStringSet("opened", opened).apply()
        true
    }

    /** Notes opened on this device (to be marked as read on Drive). */
    fun opened(): Set<String> = prefs.getStringSet("opened", emptySet()).orEmpty().toSet()

    /** Notes that are read on another device: no dot any more, and they never light up when they arrive here. Returns true if a dot went away. */
    fun applyRead(names: Collection<String>): Boolean = synchronized(LOCK) {
        val known = prefs.getStringSet("known", emptySet()).orEmpty().toMutableSet()
        val unread = prefs.getStringSet("unread", emptySet()).orEmpty().toMutableSet()
        val changedUnread = unread.removeAll(names.toSet())
        val added = known.addAll(names)
        if (changedUnread || added) prefs.edit().putStringSet("known", known).putStringSet("unread", unread).apply()
        changedUnread
    }

    /** A note the app renamed keeps its state, also when the new name was listed (and lit up as new) before this was noted. */
    fun rename(old: String, new: String): Unit = synchronized(LOCK) {
        val wasKnown = old in prefs.getStringSet("known", emptySet()).orEmpty()
        val editor = prefs.edit()
        for (key in listOf("known", "unread", "opened")) {
            val set = prefs.getStringSet(key, emptySet()).orEmpty().toMutableSet()
            if (set.remove(old)) set.add(new) else if (wasKnown) set.remove(new)
            editor.putStringSet(key, set)
        }
        editor.apply()
    }

    /** The recordings were moved to another folder under their names: what is known about them goes along. */
    fun folderMoved(from: String, to: String): Unit = synchronized(LOCK) {
        if (prefs.getString("folder", null) == from) prefs.edit().putString("folder", to).apply()
    }

    private companion object {
        /** One for all instances: the app, the Drive sync and the background workers each have their own on the same store, and a note opened during a sync must not get lost. */
        val LOCK = Any()
    }
}
