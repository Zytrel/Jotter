package app.jotter.widget

import android.content.Context
import android.util.Log
import app.jotter.R
import app.jotter.core.NoteNaming
import app.jotter.core.WidgetList
import app.jotter.core.WidgetNote
import app.jotter.data.AudioInfoCache
import app.jotter.data.ListCache
import app.jotter.data.Note
import app.jotter.data.NoteStore
import app.jotter.data.SettingsStore
import app.jotter.data.Stars
import app.jotter.data.UnreadTracker
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.time.ZoneId
import java.util.concurrent.atomic.AtomicReference

/**
 * The list of recordings as the list widgets show it, kept in a small file of the app. The home screen reads only this file:
 * a widget never lists the audio folder (slow through the storage framework) and never causes a Google Drive sync.
 *
 * The app writes the file whenever it has listed the folder anyway, and only while a list widget is on the home screen.
 */
object WidgetNotes {
    private const val TAG = "JotterWidget"
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val lock = Mutex()
    /** The newest list that still waits to be written: lists that come in quick succession are written once. */
    private val waiting = AtomicReference<List<Note>?>(null)

    private fun file(context: Context) = File(context.filesDir, "widget_notes.json")

    /** Why the folder could not be read when it was last tried for the widgets; null when it could. */
    @Volatile private var failure: Int? = null

    /** What an empty widget has to say instead of "No recordings yet" as long as no list was ever written; null once there is one. */
    fun notRead(context: Context): Int? = if (file(context).exists()) null else failure ?: R.string.working

    /** What the widgets show; empty until the app has written a list. Blocks briefly. */
    fun read(context: Context): List<WidgetNote> =
        WidgetList.decode(runCatching { file(context).takeIf { it.exists() }?.readText() }.getOrNull())

    /** The app listed its folder ([notes] is all of it): brings the list widgets up to date when something they show changed. */
    fun publish(context: Context, notes: List<Note>) {
        val app = context.applicationContext
        if (!runCatching { ListWidgetProvider.any(app) }.getOrDefault(false)) return
        waiting.set(notes)
        scope.launch {
            lock.withLock {
                val newest = waiting.getAndSet(null) ?: return@withLock
                runCatching { write(app, newest) }.onFailure { Log.w(TAG, "Cannot write the list for the widgets: ${it.message}") }
            }
        }
    }

    /**
     * Lists the audio folder (on the phone only, no Google Drive) and brings the list widgets up to date: after work in the
     * background, when a widget is added and after a restart of the phone. A folder that cannot be read leaves the list as it is.
     */
    suspend fun refresh(context: Context) {
        val app = context.applicationContext
        if (!ListWidgetProvider.any(app)) return
        withContext(Dispatchers.IO) {
            val settings = SettingsStore(app).load()
            val store = if (settings.folderSet) NoteStore(app, settings.folderUri).takeIf { it.available } else null
            val notes = if (!settings.folderSet) emptyList() else runCatching { store?.list() }.getOrNull()
            failure = if (notes != null) null else if (store == null) R.string.folder_lost else R.string.error_folder_read
            if (notes == null) {
                if (!file(app).exists()) ListWidgetProvider.updateHeaders(app)
                return@withContext
            }
            lock.withLock { write(app, notes) }
            // The folder was listed anyway: the app shows this state with its first picture when it is opened next.
            if (settings.folderSet) ListCache.publish(app, settings.folderUri, notes)
        }
    }

    /** [refresh] from where nothing can wait for it; [done] is called in any case. */
    fun refreshAsync(context: Context, done: () -> Unit = {}) {
        scope.launch {
            try {
                refresh(context)
            } catch (e: Exception) {
                Log.w(TAG, "Cannot list the recordings for the widgets: ${e.message}")
            } finally {
                done()
            }
        }
    }

    /**
     * The newest recordings with the start of their transcripts, whatever the widgets on the home screen show: for the preview
     * on a widget's settings screen. Lists the audio folder on the phone; empty without a folder or without recordings.
     */
    suspend fun preview(context: Context, count: Int = 8): List<WidgetNote> = withContext(Dispatchers.IO) {
        val app = context.applicationContext
        val settings = SettingsStore(app).load()
        val notes = if (!settings.folderSet) emptyList()
        else NoteStore(app, settings.folderUri).takeIf { it.available }?.list().orEmpty()
        val byKey = notes.associateBy { it.baseName }
        val snippets = Snippets(app)
        items(app, notes, null).sortedByDescending { it.at }.take(count)
            .map { item -> byKey[item.key]?.let { item.copy(snippet = snippets.of(it)) } ?: item }
    }

    private fun items(app: Context, notes: List<Note>, snippets: Snippets?): List<WidgetNote> {
        val unread = UnreadTracker(app)
        val stars = Stars(app)
        val info = AudioInfoCache(app)
        val zone = ZoneId.systemDefault()
        return notes.map { note ->
            WidgetNote(
                key = note.baseName,
                title = if (note.named) NoteNaming.titleOf(note.baseName) else note.baseName,
                at = NoteNaming.recordedAt(note.baseName)?.atZone(zone)?.toInstant()?.toEpochMilli() ?: note.modifiedAt,
                durationMs = info.cached(note)?.durationMs,
                unread = unread.isUnread(note.baseName),
                starred = stars.isStarred(note.baseName),
                snippet = snippets?.of(note).orEmpty(),
            )
        }
    }

    private fun write(app: Context, notes: List<Note>) {
        val snippets = if (ListWidgetProvider.wantsSnippets(app)) Snippets(app) else null
        val items = items(app, notes, snippets)
        snippets?.keepOnly(notes)
        val store = WidgetStore(app)
        val unread = items.count { it.unread }
        if (unread != store.unread()) {
            store.unread(unread)
            ListWidgetProvider.updateHeaders(app)
        }
        val text = WidgetList.encode(items)
        val file = file(app)
        val first = !file.exists()
        if (!first && file.readText() == text) {
            ListWidgetProvider.dayChanged(app)
            return
        }
        // Written beside the file and then moved over it: the home screen never reads half a list.
        val fresh = File(file.parentFile, file.name + ".new")
        fresh.writeText(text)
        if (!fresh.renameTo(file)) {
            file.writeText(text)
            fresh.delete()
        }
        if (first) ListWidgetProvider.updateHeaders(app)   // an empty widget no longer says "Working"
        ListWidgetProvider.rowsChanged(app)
    }

    /** The first line of each transcript, read once and again only when the transcript file changed. */
    private class Snippets(private val context: Context) {
        private val prefs = context.getSharedPreferences("jotter_widget_snippets", Context.MODE_PRIVATE)

        fun of(note: Note): String {
            val transcript = note.transcript ?: return ""
            val known = prefs.getString(note.baseName, null)
            val stamp = note.transcriptStamp
            if (known != null && known.substringBefore('|') == stamp) return known.substringAfter('|')
            val text = runCatching {
                context.contentResolver.openInputStream(transcript.uri)?.use { input ->
                    val buffer = ByteArray(READ_BYTES)
                    var filled = 0
                    while (filled < buffer.size) {
                        val n = input.read(buffer, filled, buffer.size - filled)
                        if (n < 0) break
                        filled += n
                    }
                    WidgetList.snippet(String(buffer, 0, filled, Charsets.UTF_8).removePrefix("\uFEFF"))
                }
            }.getOrNull() ?: return ""   // not readable right now: tried again with the next list
            prefs.edit().putString(note.baseName, "$stamp|$text").apply()
            return text
        }

        /** Forgets the lines of recordings that are gone; an empty folder is more likely one that cannot be read. */
        fun keepOnly(notes: List<Note>) {
            if (notes.isEmpty()) return
            val names = notes.mapTo(HashSet()) { it.baseName }
            val gone = prefs.all.keys.filter { it !in names }
            if (gone.isEmpty()) return
            val editor = prefs.edit()
            gone.forEach { editor.remove(it) }
            editor.apply()
        }

        private companion object {
            /** Enough for the line under the title, whatever the length of the transcript. */
            const val READ_BYTES = 1024
        }
    }
}
