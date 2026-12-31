package app.jotter.data

import android.content.Context
import android.os.Build
import android.os.SystemClock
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
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Keeps the app running while a file goes to the watch or comes from it. Google Play services only wake the app for the start of
 * a transfer. What follows does not count as work: with nothing of the app on screen Android freezes it after 10 seconds or ends
 * it, and the channel closes in the middle of the file. A job of its own keeps it (and the processor) awake until the file is
 * through. The watch app has the same.
 */
class TransferWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        // Nothing is under way after a restart of the app. A transfer that hangs is waited for until its time is up.
        while (true) {
            val last = running.value.maxOrNull() ?: break
            val left = last - SystemClock.elapsedRealtime()
            if (left <= 0) break
            withTimeoutOrNull(left) { running.first { last !in it } }
        }
        return Result.success()
    }

    companion object {
        /** For each transfer under way, until when the phone is kept awake for it at most. */
        private val running = MutableStateFlow(emptyList<Long>())

        /** Far more than a long recording takes over Bluetooth. Without an end, a stream that hangs would empty the battery. */
        private const val LONGEST_MS = 60 * 60_000L

        /** Runs [transfer] with the app kept awake. */
        inline fun <T> awake(context: Context, transfer: () -> T): T {
            val until = begin(context)
            try {
                return transfer()
            } finally {
                end(until)
            }
        }

        @PublishedApi
        internal fun begin(context: Context): Long {
            val until = SystemClock.elapsedRealtime() + LONGEST_MS
            running.update { it + until }
            runCatching {
                val request = OneTimeWorkRequestBuilder<TransferWorker>()
                    // Before Android 12 this would need a notification; apps are not frozen there yet and an ordinary job will do.
                    .apply { if (Build.VERSION.SDK_INT >= 31) setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST) }
                    .build()
                // APPEND: the job of the transfer before may just be ending and would not wait for this one.
                WorkManager.getInstance(context).enqueueUniqueWork("transfer", ExistingWorkPolicy.APPEND_OR_REPLACE, request)
            }.onFailure { Log.w("JotterWear", "Not kept awake for a transfer: ${it.message}") }
            return until
        }

        @PublishedApi
        internal fun end(until: Long) = running.update { it - until }
    }
}
