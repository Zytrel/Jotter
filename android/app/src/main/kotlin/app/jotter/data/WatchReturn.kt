package app.jotter.data

import android.content.Context
import android.media.MediaMetadataRetriever
import android.util.Log
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import app.jotter.core.WearReplace
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull
import java.io.File
import java.util.concurrent.TimeUnit

/**
 * Sends edited recordings back to the watch ("Send edited audio back to the watch"). The phone only offers: the audio goes out
 * when the watch says it still has the recording, so nothing is transferred to a watch that deleted it or is too old for this.
 */
object WatchReturn {
    private const val TAG = "JotterWear"
    private const val UNIQUE = "watch-return"
    private val sending = mutableSetOf<String>()

    private fun enabled(context: Context) = SettingsStore(context).load().run { watchReturn && folderSet }

    /** Call after recordings may have changed. Waits a moment, so that a run of changes leads to one look. */
    fun request(context: Context) {
        val app = context.applicationContext
        if (!enabled(app) || WatchCopies(app).all().isEmpty()) return
        val work = OneTimeWorkRequestBuilder<Worker>().setInitialDelay(5, TimeUnit.SECONDS).build()
        WorkManager.getInstance(app).enqueueUniqueWork(UNIQUE, ExistingWorkPolicy.REPLACE, work)
    }

    class Worker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
        override suspend fun doWork(): Result {
            val app = applicationContext
            if (!enabled(app)) return Result.success()
            val store = NoteStore(app, SettingsStore(app).load().folderUri).takeIf { it.available } ?: return Result.success()
            val copies = WatchCopies(app)
            // Not while a recording is being rewritten.
            val changed = WearProcessWorker.processLock.withLock {
                val files = store.files().associate { (file, name) -> name to file }
                copies.all().filter { !it.pending }.filter { copy ->
                    val file = files[copy.name] ?: return@filter false
                    val stamp = "${file.length()}|${file.lastModified()}"
                    if (stamp == copy.stamp) return@filter false
                    val sha = runCatching { privateCopy(app, store, copy.name) { AudioEdits.sha256(it) } }.getOrNull() ?: return@filter false
                    !sha.equals(copy.sha, ignoreCase = true).also { same -> if (same) copies.upToDate(copy.id, stamp) }
                }
            }
            changed.forEach { copy ->
                // A watch out of reach is asked again at the next change, sync or start of the app.
                runCatching { send(app, copy.node, WearReplace.OFFER_PATH, copy.id.toByteArray(Charsets.UTF_8)) }
                    .onFailure { Log.i(TAG, "The watch is not reachable: ${it.message}") }
            }
            return Result.success()
        }
    }

    private fun send(context: Context, node: String, path: String, data: ByteArray) {
        Tasks.await(Wearable.getMessageClient(context).sendMessage(node, path, data))
    }

    private fun <T> privateCopy(context: Context, store: NoteStore, name: String, use: (File) -> T): T {
        val file = store.find(name) ?: error("$name is gone")
        val tmp = File.createTempFile("watch-", ".m4a", context.cacheDir)
        try {
            store.copyOut(file, tmp)
            return use(tmp)
        } finally {
            tmp.delete()
        }
    }

    /** The watch has the recording [id] and wants the new audio. Blocks: call from the listener service. */
    fun deliver(context: Context, id: String) {
        synchronized(sending) { if (!sending.add(id)) return }
        try {
            if (!enabled(context)) return
            val copy = WatchCopies(context).get(id)?.takeIf { !it.pending } ?: return
            val store = NoteStore(context, SettingsStore(context).load().folderUri).takeIf { it.available } ?: return
            val tmp = File.createTempFile("watch-", ".m4a", context.cacheDir)
            try {
                val copied = runBlocking {
                    withTimeoutOrNull(30_000) {
                        WearProcessWorker.processLock.withLock {
                            val file = store.find(copy.name) ?: return@withLock false
                            store.copyOut(file, tmp)
                            true
                        }
                    }
                } == true
                if (!copied) return
                val sha = AudioEdits.sha256(tmp)
                if (sha.equals(copy.sha, ignoreCase = true)) return
                val header = WearReplace.header(id, tmp.length(), sha, durationOf(tmp))
                val channels = Wearable.getChannelClient(context)
                val channel = Tasks.await(channels.openChannel(copy.node, WearReplace.PATH))
                try {
                    Tasks.await(channels.getOutputStream(channel)).use { out ->
                        out.write((header + "\n").toByteArray(Charsets.UTF_8))
                        tmp.inputStream().use { it.copyTo(out) }
                        out.flush()
                    }
                } finally {
                    Tasks.await(channels.close(channel))
                }
            } finally {
                tmp.delete()
            }
        } catch (e: Exception) {
            Log.w(TAG, "Sending a recording to the watch failed: ${e.message}")
        } finally {
            synchronized(sending) { sending.remove(id) }
        }
    }

    private fun durationOf(file: File): Long {
        val retriever = MediaMetadataRetriever()
        return try {
            retriever.setDataSource(file.absolutePath)
            retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
        } catch (e: RuntimeException) {
            0L
        } finally {
            runCatching { retriever.release() }
        }
    }
}
