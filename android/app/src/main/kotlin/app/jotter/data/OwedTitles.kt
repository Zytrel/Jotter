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

    private fun all(): Map<String, OwedTitle> = prefs.all.mapNotNull { (key, value) -> OwedTitle.decode(value as? String)?.let { key to it } }.toMap()

    /**
     * Nothing in this folder waits for a title. Those that were refused too often do not, and those of another folder are not
     * this one's to ask for: they must not cost a listing of this one with every run.
     */
    val nothingWaits get() = prefs.all.none { (key, value) -> work.owns(key) && OwedTitle.decode(value as? String)?.givenUp == false }

    /** The service refuses whatever it is asked, as far as is known. */
    val settingsWrong get() = all().values.any { it.why == OwedTitle.Why.Settings }

    /** The service refused another recording than [fileName] too ([OwedTitle.settingsInDoubt]). */
    fun othersRefused(fileName: String) = OwedTitle.settingsInDoubt((all() - work.key(fileName)).values)

    /** Changes what is noted for all recordings, in every folder: the settings of the service are the same for them. */
    fun changeAll(change: OwedTitle.() -> OwedTitle) {
        val changed = all().mapValues { it.value to it.value.change() }.filterValues { (old, new) -> old != new }
        if (changed.isNotEmpty()) prefs.edit().apply { changed.forEach { (key, value) -> putString(key, value.second.encode()) } }.apply()
    }

    /** Forgets what is not among [fileNames], which are all recordings of this folder. */
    fun keepOnly(fileNames: Sequence<String>) {
        val gone = work.obsolete(prefs.all, fileNames)
        if (gone.isNotEmpty()) prefs.edit().apply { gone.forEach(::remove) }.apply()
    }

    fun clear() { if (prefs.all.isNotEmpty()) prefs.edit().clear().apply() }
}
