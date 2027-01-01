package app.jotter.data

import android.content.Context
import app.jotter.core.AudioWork

/**
 * Recordings in which the cloud service found no speech and that stay anyway (they have a title or a star). They are not sent
 * again until the file changes or the user asks for it: each of them used to be transcribed, and paid for, again at every start
 * and every refresh.
 */
class SilentNotes(context: Context, folder: String) {
    private val prefs = context.getSharedPreferences("jotter_silent", Context.MODE_PRIVATE)
    private val work = AudioWork(folder)
    private fun stamp(note: Note) = work.stamp(note.fileName, note.size, note.modifiedAt)

    fun add(note: Note) = prefs.edit().putBoolean(stamp(note), true).apply()

    operator fun contains(note: Note) = prefs.contains(stamp(note))

    /** Forgets recordings that are gone or have changed; [notes] is the whole folder. */
    fun keepOnly(notes: List<Note>) {
        val saved = prefs.all
        if (saved.isEmpty()) return
        val gone = saved.keys.filterTo(hashSetOf()) { work.owns(it) || saved[it] is Long }
        if (gone.isEmpty()) return
        val edit = prefs.edit()
        for (note in notes) {
            gone.remove(stamp(note))
            // Migrate matching legacy entries once, without resending the recordings after an update.
            if (saved[note.fileName] == note.modifiedAt) edit.putBoolean(stamp(note), true)
        }
        if (gone.isNotEmpty()) {
            gone.forEach { edit.remove(it) }
            edit.apply()
        }
    }
}
