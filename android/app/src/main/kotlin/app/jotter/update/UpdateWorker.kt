package app.jotter.update

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import app.jotter.core.AppUpdates
import app.jotter.data.SettingsStore
import java.util.concurrent.TimeUnit

/** The daily look for a new version while the app is not open, and the installation that needs nobody. */
class UpdateWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        if (!AppUpdater.AVAILABLE) return Result.success()
        val updater = AppUpdater.get(applicationContext)
        if (inputData.getBoolean(INSTALL, false)) return when (updater.installQuietly { isStopped }) {
            AppUpdater.Quiet.Done -> Result.success()
            AppUpdater.Quiet.Busy -> Result.retry()
            // The next daily check asks for it again.
            AppUpdater.Quiet.Failed -> if (runAttemptCount < 3) Result.retry() else Result.failure()
        }
        if (!SettingsStore(applicationContext).load().checkForUpdates) return Result.success()
        // Half a day, not a whole one: Android runs this a little early or late, and a check by the open app counts too.
        if (!AppUpdates.due(UpdateStore(applicationContext).lastCheck, System.currentTimeMillis(), AppUpdates.DAY_MS / 2)) return Result.success()
        val found = runCatching { updater.look() }
        if (found.isFailure) return if (runAttemptCount < 3) Result.retry() else Result.success()
        found.getOrNull()?.let { updater.announce(it) }
        return Result.success()
    }

    companion object {
        private const val CHECK_WORK = "update-check"
        private const val INSTALL_WORK = "update-install"
        private const val INSTALL = "install"

        fun schedule(context: Context, on: Boolean) {
            val work = WorkManager.getInstance(context)
            if (!on) { work.cancelUniqueWork(CHECK_WORK); work.cancelUniqueWork(INSTALL_WORK); return }
            val request = PeriodicWorkRequestBuilder<UpdateWorker>(1, TimeUnit.DAYS)
                .setInitialDelay(1, TimeUnit.DAYS)   // the app itself checks when it is opened
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .build()
            work.enqueueUniquePeriodicWork(CHECK_WORK, ExistingPeriodicWorkPolicy.KEEP, request)
        }

        /** Not over mobile data: the app is large. While a recording is made or processed it tries again a quarter of an hour later. */
        fun install(context: Context) {
            val request = OneTimeWorkRequestBuilder<UpdateWorker>()
                .setInputData(workDataOf(INSTALL to true))
                .setInitialDelay(1, TimeUnit.MINUTES)   // not when the app is only left for a moment
                .setBackoffCriteria(BackoffPolicy.LINEAR, 15, TimeUnit.MINUTES)
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.UNMETERED).build())
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(INSTALL_WORK, ExistingWorkPolicy.KEEP, request)
        }

        fun cancelInstall(context: Context) { WorkManager.getInstance(context).cancelUniqueWork(INSTALL_WORK) }
    }
}
