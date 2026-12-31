package app.jotter.data

import android.content.Context
import app.jotter.core.AudioWork
import app.jotter.core.OwedTitle

/**
 * The recordings of a folder that have only a plain title because the service gave none ([OwedTitle]). By file name, and on
 * purpose not carried along when a recording is renamed: whoever gave it another name, by hand or on another device, decided on
 * its title.
 */
class OwedTitles(context: Context, folder: String) {
    private val prefs = context.getSharedPreferences("jotter_owed_titles", Context.MODE_PRIVATE)
    private val work = AudioWork(folder)

    operator fun get(fileName: String): OwedTitle? = OwedTitle.decode(prefs.getString(work.key(fileName), null))

    operator fun set(fileName: String, owed: OwedTitle?) {
        val key = work.key(fileName)
        if (owed == null && !prefs.contains(key)) return
        prefs.edit().apply { if (owed == null) remove(key) else putString(key, owed.encode()) }.apply()
    }

    val isEmpty get() = prefs.all.isEmpty()

    /** Forgets what is not among [fileNames], which are all recordings of this folder. */
    fun keepOnly(fileNames: Sequence<String>) {
        val gone = work.obsolete(prefs.all, fileNames)
        if (gone.isNotEmpty()) prefs.edit().apply { gone.forEach(::remove) }.apply()
    }

    fun clear() { if (!isEmpty) prefs.edit().clear().apply() }
}
