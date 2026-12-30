package app.jotter.data

import android.content.Context
import android.os.Build
import android.util.Log
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.OutOfQuotaPolicy
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update

/**
 * Keeps the app running while a file goes to the watch or comes from it. Google Play services only wake the app for the start of
 * a transfer. What follows does not count as work: with nothing of the app on screen Android freezes it after 10 seconds or ends
 * it, and the channel closes in the middle of the file. A job of its own keeps it (and the processor) awake until the file is
 * through. The watch app has the same.
 */
class TransferWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        running.first { it == 0 }   // also right after a restart of the app: then nothing is under way any more
        return Result.success()
    }

    companion object {
        private val running = MutableStateFlow(0)

        /** Runs [transfer] with the app kept awake. */
        inline fun <T> awake(context: Context, transfer: () -> T): T {
            begin(context)
            try {
                return transfer()
            } finally {
                end()
            }
        }

        @PublishedApi
        internal fun begin(context: Context) {
            running.update { it + 1 }
            runCatching {
                val request = OneTimeWorkRequestBuilder<TransferWorker>()
                    // Before Android 12 this would need a notification; apps are not frozen there yet and an ordinary job will do.
                    .apply { if (Build.VERSION.SDK_INT >= 31) setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST) }
                    .build()
                // APPEND: the job of the transfer before may just be ending and would not wait for this one.
                WorkManager.getInstance(context).enqueueUniqueWork("transfer", ExistingWorkPolicy.APPEND_OR_REPLACE, request)
            }.onFailure { Log.w("JotterWear", "Not kept awake for a transfer: ${it.message}") }
        }

        @PublishedApi
        internal fun end() = running.update { it - 1 }
    }
}
