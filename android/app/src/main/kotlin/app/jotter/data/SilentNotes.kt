package app.jotter.data

import android.content.Context

/**
 * Recordings in which the cloud service found no speech and that stay anyway (they have a title or a star). They are not sent
 * again until the file changes or the user asks for it: each of them used to be transcribed, and paid for, again at every start
 * and every refresh.
 */
class SilentNotes(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_silent", Context.MODE_PRIVATE)

    fun add(note: Note) = prefs.edit().putLong(note.fileName, note.modifiedAt).apply()

    operator fun contains(note: Note) = prefs.contains(note.fileName) && prefs.getLong(note.fileName, 0) == note.modifiedAt

    /** Forgets recordings that are gone or have changed; [notes] is the whole folder. */
    fun keepOnly(notes: List<Note>) {
        val current = notes.associate { it.fileName to it.modifiedAt }
        val gone = prefs.all.filter { (name, stamp) -> current[name] != stamp }.keys
        if (gone.isEmpty()) return
        prefs.edit().apply { gone.forEach { remove(it) } }.apply()
    }
}
