package app.jotter.cloud

import android.app.Application
import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.WorkerParameters
import app.jotter.data.NoteStore
import app.jotter.data.SettingsStore
import app.jotter.data.WearProcessWorker
import app.jotter.widget.WidgetNotes
import kotlinx.coroutines.sync.withLock

/**
 * Background run of the Drive sync, only with a network connection: by the clock (see [DriveManager.schedule]), or because one is
 * owed (see [DriveManager.syncInBackground]) or has failed ([OWED_SINCE]).
 */
class DriveSyncWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val app = applicationContext as Application
        val drive = DriveManager.get(app)
        if (!drive.enabled) return Result.success()
        val settings = SettingsStore(app).load()
        if (!settings.folderSet) return Result.success()
        val store = NoteStore(app, settings.folderUri).takeIf { it.available } ?: return Result.success()
        // Not while a recording is being transcribed, renamed or edited (the app or the worker for new recordings): the sync
        // would upload a file that is half rewritten, or miss one that just got its title. The app's own sync waits the same way.
        val owedSince = inputData.getLong(OWED_SINCE, 0)
        val report = WearProcessWorker.processLock.withLock {
            if (owedSince > 0 && drive.lastSync >= owedSince) return Result.success()   // another sync went through since that failure
            drive.sync(store, settings.trash, settings.keepsOriginalsInDrive, retrying = owedSince > 0)   // problems are shown in the Drive settings
        }
        // What the sync brought shows in the list widgets too (they never sync themselves). With the app open its view model does this.
        if (WearProcessWorker.viewModels == 0) runCatching { WidgetNotes.refresh(app) }
        // A new recording may be among it: a cloud service transcribes it now, not only when the app is opened.
        if ((report?.downloaded ?: 0) > 0 && settings.cloud.cloudSpeech) WearProcessWorker.start(app)
        return Result.success()
    }

    companion object {
        /** When the sync failed that this run makes up for (epoch millis); not set for every other run. */
        const val OWED_SINCE = "owed_since"
    }
}
