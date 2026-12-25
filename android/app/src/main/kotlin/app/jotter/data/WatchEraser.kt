package app.jotter.data

import android.app.Application
import android.content.Context
import android.util.Log
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import app.jotter.cloud.DriveManager
import app.jotter.cloud.DriveSyncWorker
import app.jotter.core.WatchErase
import app.jotter.core.WearReplace
import app.jotter.widget.WidgetNotes
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.sync.withLock

/**
 * "Full sync" on the watch: deletes the recordings the user deleted there ([WatchErase] says which and when not). A request is
 * noted first and carried out by a worker, so that it is not lost with the short life of the listener service; the watch is
 * answered when it is done, and says it again until then.
 */
object WatchEraser {
    private const val TAG = "JotterWear"
    private const val UNIQUE = "watch-erase"

    /** Guards the noted requests between the listener service, which writes them, and the worker, which clears old ones away. */
    private val NOTES = Any()

    private val _erased = MutableSharedFlow<String>(extraBufferCapacity = 16)

    /** A recording was deleted on the watch's request (its name without extension): the open app drops it from player and list. */
    val erased: SharedFlow<String> = _erased.asSharedFlow()

    private fun prefs(context: Context) = context.getSharedPreferences("jotter_watch_erase", Context.MODE_PRIVATE)

    /** Call from the listener service with the payload of [WearReplace.ERASE_PATH]. */
    fun request(context: Context, node: String, payload: String) {
        val request = WatchErase.parse(payload) ?: return
        val app = context.applicationContext
        synchronized(NOTES) { prefs(app).edit().putString(request.id, WatchErase.note(System.currentTimeMillis(), node, payload)).apply() }
        // A run that is deleting right now is not cut off: this one follows it.
        WorkManager.getInstance(app).enqueueUniqueWork(UNIQUE, ExistingWorkPolicy.APPEND_OR_REPLACE, OneTimeWorkRequestBuilder<Worker>().build())
    }

    class Worker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
        override suspend fun doWork(): Result {
            val app = applicationContext
            val prefs = prefs(app)
            val waiting = mutableListOf<Pair<String, WatchErase.Request>>()
            // Under the lock: a request that comes in right now is not taken for an old one.
            synchronized(NOTES) {
                val now = System.currentTimeMillis()
                val editor = prefs.edit()
                var dropped = 0
                for ((id, value) in prefs.all) {
                    val noted = (value as? String)?.let { WatchErase.noted(id, it) }
                    if (noted != null && noted.stands(now)) {
                        waiting += noted.node to noted.request
                    } else {
                        // Not said again by the watch for a day: dropped, not carried out late. A watch that still means it says it again.
                        editor.remove(id)
                        dropped++
                    }
                }
                if (dropped > 0) {
                    Log.i(TAG, "Dropped $dropped deletion request(s) of the watch that waited too long")
                    editor.apply()
                }
            }
            if (waiting.isEmpty()) return Result.success()
            val settings = SettingsStore(app).load()
            val store = if (settings.folderSet) NoteStore(app, settings.folderUri).takeIf { it.available } else null
            val copies = WatchCopies(app)
            val stars = Stars(app)
            val answered = mutableListOf<Pair<String, String>>()
            val deleted = mutableListOf<String>()
            // Not while a recording is being transcribed, renamed or edited: its file and its name are in flux then.
            WearProcessWorker.processLock.withLock {
                val notes = runCatching { store?.list() }.getOrNull()
                for ((node, request) in waiting) {
                    val copy = copies.get(request.id)
                    val folder = if (notes == null) "" else store?.treeUri.orEmpty()
                    when (WatchErase.step(request, copy, folder, notes.orEmpty().map { it.fileName }, stars::isStarred)) {
                        WatchErase.Step.Wait -> continue
                        WatchErase.Step.Keep -> {}
                        WatchErase.Step.Delete -> {
                            val note = notes!!.first { it.fileName == copy!!.name }
                            // The way a deletion by hand goes: into "Recently deleted" unless that is switched off.
                            val done = runCatching { if (settings.trash) store!!.moveToTrash(note) else store!!.delete(note) }
                                .onFailure { Log.w(TAG, "Deleting ${note.fileName} for the watch failed: ${it.message}") }
                            if (done.isFailure) continue   // no answer: the watch says it again
                            deleted += note.baseName
                        }
                    }
                    // The watch's copy is gone either way, so there is nothing left to keep up to date or to delete there.
                    copies.forget(request.id)
                    answered += node to request.id
                }
            }
            for ((node, id) in answered) {
                // Without the answer the watch asks again, and is then told at once: the recording is not known any more.
                runCatching { Tasks.await(Wearable.getMessageClient(app).sendMessage(node, WearReplace.ERASED_PATH, id.toByteArray(Charsets.UTF_8))) }
                prefs.edit().remove(id).apply()
            }
            if (deleted.isNotEmpty()) {
                deleted.forEach { _erased.tryEmit(it) }
                // With a view model alive it reads the list again and syncs; without one the widgets and Drive hear it from here.
                if (WearProcessWorker.viewModels == 0) {
                    runCatching { WidgetNotes.refresh(app) }
                    if (DriveManager.get(app as Application).enabled) {
                        val sync = OneTimeWorkRequestBuilder<DriveSyncWorker>()
                            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()).build()
                        WorkManager.getInstance(app).enqueueUniqueWork("watch-erase-sync", ExistingWorkPolicy.REPLACE, sync)
                    }
                }
            }
            return Result.success()
        }
    }
}
