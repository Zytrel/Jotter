package app.jotter.wear

import android.content.Context
import android.os.Build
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
 * Keeps the app running while a file comes in from the phone. Google Play services only wake the app for the start of a transfer.
 * Reading it afterwards does not count as work: with nothing of the app on screen Android freezes it after some seconds or ends
 * it, and the channel closes in the middle of the file. A job of its own keeps it (and the processor) awake until the file is here.
 */
class ReceiveWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        incoming.first { it == 0 }   // also right after a restart of the app: then nothing is coming in any more
        return Result.success()
    }

    companion object {
        private val incoming = MutableStateFlow(0)

        /** Runs [receive], which blocks, with the app kept awake. */
        fun <T> awake(context: Context, receive: () -> T): T {
            incoming.update { it + 1 }
            try {
                runCatching { enqueue(context) }.onFailure { android.util.Log.w("Jotter", "Not kept awake while receiving: ${it.message}") }
                return receive()
            } finally {
                incoming.update { it - 1 }
            }
        }

        private fun enqueue(context: Context) {
            val request = OneTimeWorkRequestBuilder<ReceiveWorker>()
                // Before Android 12 this would need a notification; an ordinary job has to do there.
                .apply { if (Build.VERSION.SDK_INT >= 31) setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST) }
                .build()
            // APPEND: the job of the file before may just be ending and would not wait for this one.
            WorkManager.getInstance(context).enqueueUniqueWork("receive", ExistingWorkPolicy.APPEND_OR_REPLACE, request)
        }
    }
}
