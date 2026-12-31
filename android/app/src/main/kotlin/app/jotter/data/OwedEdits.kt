package app.jotter.data

import android.content.Context
import app.jotter.core.AudioWork

/**
 * Recordings that a cloud service transcribed before the Processing settings (de-click, normalize, trim ...) were applied to them,
 * which happens in the background: their audio is edited when the app is opened, the transcript stays. Use the actual file
 * in its folder and verify the digest of the audio sent to the service before editing. Providers can report zero size and time.
 */
class OwedEdits(context: Context, folder: String) {
    private val prefs = context.getSharedPreferences("jotter_owed_edits", Context.MODE_PRIVATE)
    private val work = AudioWork(folder)

    fun add(note: Note, digest: String) = prefs.edit().putString(work.key(note.fileName), digest).apply()

    fun digest(note: Note): String? = prefs.getString(work.key(note.fileName), null)?.let { AudioWork.digestOf(it) }

    /** The edit failed. It is tried again at the next opening, [AudioWork.TRIES] times in all: then the recording stays as it is. */
    fun failed(note: Note) {
        val key = work.key(note.fileName)
        val saved = prefs.getString(key, null) ?: return
        val next = AudioWork.afterFailure(saved)
        prefs.edit().apply { if (next == null) remove(key) else putString(key, next) }.apply()
    }

    operator fun contains(note: Note) = prefs.contains(work.key(note.fileName))

    fun renamed(from: String, to: String) {
        val digest = prefs.getString(work.key(from), null) ?: return
        prefs.edit().remove(work.key(from)).putString(work.key(to), digest).apply()
    }

    fun remove(note: Note) { if (note in this) prefs.edit().remove(work.key(note.fileName)).apply() }

    /** Forget only entries in this folder. Old size/time-only markers cannot safely identify a recording. */
    fun keepOnly(notes: List<Note>) {
        val gone = work.obsolete(prefs.all, notes.asSequence().map { it.fileName })
        if (gone.isNotEmpty()) prefs.edit().apply { gone.forEach(::remove) }.apply()
    }
}
