package app.jotter.data

import android.content.Context
import app.jotter.core.OldRecordings
import java.time.LocalDateTime

/**
 * "Delete old recordings" on the phone: finds the recordings that are older than the period and removes them the way a
 * deletion by hand goes (into "Recently deleted" unless that is switched off, and from there through Drive to the other
 * devices and to a watch). Runs once a day and right after the setting changed. All calls block.
 */
object OldCleaner {
    private const val PREFS = "jotter_old"
    private const val LAST = "last"
    private const val DAY_MS = 24L * 60 * 60 * 1000

    /** The note that is open in the app: it stays for now (it may be edited or playing). */
    @Volatile var openNote: String? = null

    private fun prefs(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    /** Whether the daily look is due. A time in the future (the clock was set back) counts as due. */
    fun isDue(context: Context, now: Long = System.currentTimeMillis()): Boolean {
        val last = prefs(context).getLong(LAST, 0)
        return last <= 0 || last > now || now - last >= DAY_MS
    }

    /** The setting changed: the next opportunity is taken, not the one a day later. */
    fun dueNow(context: Context) = prefs(context).edit().remove(LAST).apply()

    /** The recordings a period of [value] [unit] would remove now; null when that period is not usable. */
    fun find(store: NoteStore, value: Int, unit: String, stars: Stars, skip: (String) -> Boolean = { false }): OldRecordings.Found? {
        val cutoff = OldRecordings.cutoff(value, unit, LocalDateTime.now()) ?: return null
        val notes = store.list().map { OldRecordings.Entry(it.baseName, it.transcript != null, it.modifiedAt) }
        return OldRecordings.find(notes, cutoff, stars::isStarred, skip = skip)
    }

    /**
     * Removes the old recordings and returns how many went. With Drive, call only right after a sync that went through, so
     * that the stars and the shared setting are current, and with [skip] for what Drive does not have yet.
     */
    fun run(context: Context, store: NoteStore, settings: JotterSettings, skip: (String) -> Boolean = { false }): Int {
        if (!settings.deleteOld) return 0
        val stars = Stars(context)
        val open = openNote
        val found = find(store, settings.deleteOldValue, settings.deleteOldUnit, stars) { it == open || skip(it) } ?: return 0
        prefs(context).edit().putLong(LAST, System.currentTimeMillis()).apply()
        if (found.old.isEmpty()) return 0
        val notes = store.list().associateBy { it.baseName }
        var removed = 0
        for (name in found.old) {
            val note = notes[name] ?: continue
            if (stars.isStarred(name)) continue   // starred a moment ago
            try {
                if (settings.trash) store.moveToTrash(note) else store.delete(note)
                removed++
            } catch (e: Exception) {
                android.util.Log.w("Jotter", "Old recording could not be removed: $name: ${e.message}")
            }
        }
        if (removed > 0) android.util.Log.i("Jotter", "Old recordings: $removed removed (older than ${settings.deleteOldValue} ${settings.deleteOldUnit})")
        return removed
    }
}
