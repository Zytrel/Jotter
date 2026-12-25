package app.jotter.data

import android.content.Context
import app.jotter.core.OldRecordings
import java.time.LocalDateTime

/**
 * "Delete old recordings" on the phone: finds the recordings that are older than the period, with or without a transcript,
 * and removes them the way a deletion by hand goes (into "Recently deleted" unless that is switched off, and from there
 * through Drive to the other devices and to a watch). Runs once a day, right after the setting changed and when the
 * processing left a recording for it. All calls block.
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

    private fun entries(notes: List<Note>, dates: Map<String, LocalDateTime>) =
        notes.map { OldRecordings.Entry(it.baseName, it.modifiedAt, dates[it.baseName.lowercase()]) }

    /** The recordings a period of [value] [unit] would remove now; null when that period is not usable. [dates]: see DriveManager.recordedDates. */
    fun find(store: NoteStore, value: Int, unit: String, stars: Stars, dates: Map<String, LocalDateTime>): OldRecordings.Found? {
        val cutoff = OldRecordings.cutoff(value, unit, LocalDateTime.now()) ?: return null
        return OldRecordings.find(entries(store.list(), dates), cutoff, stars::isStarred)
    }

    @Volatile private var left: Set<String> = emptySet()

    /**
     * For the processing: the recordings among [notes] that still wait for their transcript or title and that the clean-up
     * takes at its next turn. They are left as they are (nothing is transcribed only to be removed right after), and the
     * clean-up is asked for at the next opportunity. Empty while the option is off.
     */
    fun leaves(context: Context, settings: JotterSettings, notes: List<Note>, dates: () -> Map<String, LocalDateTime>): Set<String> {
        if (!settings.deleteOld) return emptySet()
        val cutoff = OldRecordings.cutoff(settings.deleteOldValue, settings.deleteOldUnit, LocalDateTime.now()) ?: return emptySet()
        val stars = Stars(context)
        val old = OldRecordings.find(entries(notes.filter { !it.named || it.transcript == null }, dates()), cutoff, stars::isStarred).old.toSet()
        if (old.isNotEmpty() && old != left) dueNow(context)   // once for these, not at every look at the folder
        left = old
        return old
    }

    /**
     * Removes the old recordings and returns how many went. With Drive, call only right after a sync that went through, so
     * that the stars and the shared setting are current, and with [skip] for what Drive does not have yet.
     */
    fun run(context: Context, store: NoteStore, settings: JotterSettings, dates: Map<String, LocalDateTime>, skip: (String) -> Boolean = { false }): Int {
        if (!settings.deleteOld) return 0
        val cutoff = OldRecordings.cutoff(settings.deleteOldValue, settings.deleteOldUnit, LocalDateTime.now()) ?: return 0
        val stars = Stars(context)
        val open = openNote
        val notes = store.list()
        val growing = NoteStore.stillWritten(notes)   // something else is still writing it into the folder
        val found = OldRecordings.find(entries(notes, dates), cutoff, stars::isStarred) { it == open || it in growing || skip(it) }
        prefs(context).edit().putLong(LAST, System.currentTimeMillis()).apply()
        if (found.old.isEmpty()) return 0
        val byName = notes.associateBy { it.baseName }
        var removed = 0
        for (name in found.old) {
            val note = byName[name] ?: continue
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
