package app.jotter.cloud

import android.app.Application
import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.WorkerParameters
import app.jotter.data.NoteStore
import app.jotter.data.SettingsStore

/** Periodic background run of the Drive sync (only with a network connection, see [DriveManager.schedule]). */
class DriveSyncWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val app = applicationContext as Application
        val drive = DriveManager.get(app)
        if (!drive.enabled) return Result.success()
        val settings = SettingsStore(app).load()
        if (!settings.folderSet) return Result.success()
        val store = NoteStore(app, settings.folderUri).takeIf { it.available } ?: return Result.success()
        drive.sync(store, settings.trash, settings.keepsOriginalsInDrive)   // problems are shown in the Drive settings; the next period tries again
        return Result.success()
    }
}
