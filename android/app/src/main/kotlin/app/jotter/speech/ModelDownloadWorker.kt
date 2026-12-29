package app.jotter.speech

import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Context
import android.content.pm.ServiceInfo
import android.os.Build
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.ForegroundInfo
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import app.jotter.R
import app.jotter.core.ModelDownload
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.withContext

/** Where the download of the speech model stands. */
data class ModelState(val installed: Boolean = false, val percent: Int? = null, val error: String? = null)

/** Fetches the speech model, also while the app is left; a broken connection goes on where it stopped at the next try. */
class ModelDownloadWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val download = ModelDownload()
        val dir = LocalSpeech.folder(applicationContext)
        dir.mkdirs()
        if (dir.usableSpace + dir.walk().sumOf { if (it.isFile) it.length() else 0L } < download.totalBytes + SPARE) {
            return@withContext Result.failure(workDataOf(ERROR to applicationContext.getString(R.string.speech_model_no_space)))
        }
        // Without the notification the download still runs, only not as long as it may need.
        runCatching { setForeground(foreground()) }
        var shown = -1
        try {
            download.run(dir, cancelled = { isStopped }) { bytes ->
                val percent = (bytes * 100 / download.totalBytes).toInt()
                if (percent != shown) {
                    shown = percent
                    setProgressAsync(workDataOf(PERCENT to percent))
                }
            }
            Result.success()
        } catch (e: Exception) {
            Log.w("Jotter", "Downloading the speech model failed: ${e.message}")
            Result.failure(workDataOf(ERROR to (e.message ?: e.javaClass.simpleName)))
        }
    }

    private fun foreground(): ForegroundInfo {
        applicationContext.getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, applicationContext.getString(R.string.speech_model_channel), NotificationManager.IMPORTANCE_LOW),
        )
        val notification = NotificationCompat.Builder(applicationContext, CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_feather)
            .setContentTitle(applicationContext.getString(R.string.speech_model_downloading_notification))
            .setOngoing(true)
            .build()
        val type = if (Build.VERSION.SDK_INT >= 29) ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC else 0
        return ForegroundInfo(7203, notification, type)
    }

    companion object {
        private const val UNIQUE = "speech-model"
        private const val CHANNEL = "speech-model"
        private const val PERCENT = "percent"
        private const val ERROR = "error"
        private const val SPARE = 200_000_000L

        fun start(context: Context) {
            val request = OneTimeWorkRequestBuilder<ModelDownloadWorker>()
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(UNIQUE, ExistingWorkPolicy.KEEP, request)
        }

        fun cancel(context: Context) {
            WorkManager.getInstance(context).cancelUniqueWork(UNIQUE)
        }

        fun delete(context: Context) {
            cancel(context)
            LocalSpeech.folder(context).deleteRecursively()
        }

        fun state(context: Context): Flow<ModelState> =
            WorkManager.getInstance(context).getWorkInfosForUniqueWorkFlow(UNIQUE).map { infos ->
                val info = infos.firstOrNull()
                val installed = LocalSpeech.installed(context)
                ModelState(
                    installed = installed,
                    percent = when (info?.state) {
                        WorkInfo.State.ENQUEUED, WorkInfo.State.BLOCKED -> 0
                        WorkInfo.State.RUNNING -> info.progress.getInt(PERCENT, 0)
                        else -> null
                    },
                    error = if (!installed && info?.state == WorkInfo.State.FAILED) info.outputData.getString(ERROR) else null,
                )
            }
    }
}
