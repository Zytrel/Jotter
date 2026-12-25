package app.jotter.data

import android.content.Context
import android.util.Log
import app.jotter.core.CachedNote
import app.jotter.core.NoteListCache
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.io.File
import java.util.concurrent.atomic.AtomicReference

/**
 * The list of recordings as the app last read it from its folder, kept in a small file: the app shows it with its first
 * picture and reads the folder behind it (see [NoteListCache]). Written whenever the folder was listed anyway; nothing is
 * listed for it, and Google Drive is never asked.
 *
 * Unread dots and stars are not in the file: they are looked up when the list is shown, so they are never out of date.
 */
object ListCache {
    private const val TAG = "Jotter"
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val lock = Mutex()
    /** The newest list that still waits to be written: lists that come in quick succession are written once. */
    private val waiting = AtomicReference<Pair<String, List<Note>>?>(null)
    /** What the file holds, as far as this process knows: the same list is not written again. */
    @Volatile private var written: String? = null

    private fun file(context: Context) = File(context.filesDir, "list_cache.txt")

    /**
     * The recordings of [folder] as they were last listed; null when there is nothing usable (first start, another folder,
     * a file from another version or a damaged one). Blocks briefly: one small file of the app, no storage framework.
     */
    fun read(context: Context, folder: String): List<CachedNote>? =
        NoteListCache.decode(runCatching { file(context).takeIf { it.exists() }?.readText() }.getOrNull(), folder)

    /** [folder] was listed and [notes] is all of it. Returns at once; the file is written in the background. */
    fun publish(context: Context, folder: String, notes: List<Note>) {
        val app = context.applicationContext
        waiting.set(folder to notes)
        scope.launch {
            lock.withLock {
                val (newestFolder, newest) = waiting.getAndSet(null) ?: return@withLock
                runCatching { write(app, newestFolder, newest) }.onFailure { Log.w(TAG, "Cannot keep the list for the next start: ${it.message}") }
            }
        }
    }

    /** The folder can no longer be read: its list is not shown at the next start. */
    fun clear(context: Context) {
        val app = context.applicationContext
        waiting.set(null)
        scope.launch {
            lock.withLock {
                written = null
                runCatching { file(app).delete() }
            }
        }
    }

    private fun write(app: Context, folder: String, notes: List<Note>) {
        val info = AudioInfoCache(app)
        val text = NoteListCache.encode(folder, notes.map { note ->
            val details = info.cached(note)
            CachedNote(note.baseName, note.extension, note.modifiedAt, note.transcript != null, details?.durationMs, details?.size)
        })
        val file = file(app)
        if (written == null) written = runCatching { file.takeIf { it.exists() }?.readText() }.getOrNull()
        if (text == written) return
        // Written beside the file and then moved over it: the next start never reads half a list.
        val fresh = File(file.parentFile, file.name + ".new")
        fresh.writeText(text)
        if (!fresh.renameTo(file)) {
            file.writeText(text)
            fresh.delete()
        }
        written = text
    }
}
