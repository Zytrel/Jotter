package app.jotter.data

import android.content.Context

/**
 * Recordings that a cloud service transcribed before the Processing settings (de-click, normalize, trim ...) were applied to them,
 * which happens in the background: their audio is edited when the app is opened, the transcript stays. Known by size and time, so
 * a new name does not matter, and a recording whose audio was edited, restored or replaced meanwhile is no longer meant.
 */
class OwedEdits(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_owed_edits", Context.MODE_PRIVATE)

    private fun stamp(note: Note) = "${note.size}|${note.modifiedAt}"

    fun add(note: Note) = prefs.edit().putBoolean(stamp(note), true).apply()

    operator fun contains(note: Note) = prefs.contains(stamp(note))

    fun remove(note: Note) { if (note in this) prefs.edit().remove(stamp(note)).apply() }

    /** Forgets recordings that are gone or have other audio now; [notes] is the whole folder. */
    fun keepOnly(notes: List<Note>) {
        val gone = prefs.all.keys.let { known -> if (known.isEmpty()) return else known - notes.mapTo(HashSet(), ::stamp) }
        if (gone.isNotEmpty()) prefs.edit().apply { gone.forEach(::remove) }.apply()
    }

    fun clear() { if (prefs.all.isNotEmpty()) prefs.edit().clear().apply() }
}
