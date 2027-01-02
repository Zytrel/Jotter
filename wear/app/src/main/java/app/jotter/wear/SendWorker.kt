package app.jotter.wear

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import java.util.concurrent.TimeUnit

/** Automatic requests must not replace a manual retry when auto sync is off. Only the initial request can bypass the ack wait. */
internal enum class SendMode {
    Skip, Normal, Force;

    companion object {
        fun forRequest(autoSync: Boolean, manual: Boolean, force: Boolean, attempt: Int) = when {
            !manual && !autoSync -> Skip
            force && attempt == 0 -> Force
            else -> Normal
        }
    }
}

/**
 * Sends queued notes. While notes remain (phone unreachable, or sent and waiting for the ack) the work is retried
 * with exponential backoff; the ack or a reachable phone usually triggers it earlier.
 */
class SendWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        NoteStore.get(applicationContext).tidy()
        val mode = SendMode.forRequest(WatchSettings.get(applicationContext).autoSync.value,
            inputData.getBoolean(KEY_MANUAL, false), inputData.getBoolean(KEY_FORCE, false), runAttemptCount)
        if (mode == SendMode.Skip) return Result.success()
        return when (NoteSender(applicationContext).sendPending(force = mode == SendMode.Force)) {
            NoteSender.Outcome.NOTHING_PENDING -> Result.success()
            else -> Result.retry()
        }
    }

    companion object {
        private const val UNIQUE_NAME = "send-notes"
        private const val KEY_FORCE = "force"
        private const val KEY_MANUAL = "manual"

        /** Safety net: tries to deliver queued notes every 15 minutes (the minimum WorkManager allows). */
        fun schedulePeriodic(context: Context) {
            val request = androidx.work.PeriodicWorkRequestBuilder<SendWorker>(15, TimeUnit.MINUTES).build()
            WorkManager.getInstance(context).enqueueUniquePeriodicWork(
                "send-notes-periodic",
                androidx.work.ExistingPeriodicWorkPolicy.KEEP,
                request,
            )
        }

        /**
         * The app opened or "Auto sync" was just switched on. Notes sent a moment ago and still waiting for the ack
         * are left alone. A pass that is already sending is not interrupted, or its note would go out twice.
         */
        fun sendWaiting(context: Context) {
            if (!NoteSender.isSending) enqueue(context, force = false)
        }

        /**
         * A recording was just finished: it goes out now. A pass that is sending is not stopped for it (the recording on its
         * way would start over); it takes the new one along when it is through. With auto sync off the note waits for "Send now".
         */
        fun sendNew(context: Context) {
            enqueue(context, force = false, takeAlong = true)
        }

        /** The phone came into reach: sends what is waiting, without stopping a pass that is already sending to it. */
        fun phoneReachable(context: Context) {
            enqueue(context, force = true, takeAlong = true)
        }

        fun sendNow(context: Context) = enqueue(context, force = true, manual = true)

        private fun enqueue(context: Context, force: Boolean, manual: Boolean = false, takeAlong: Boolean = false) {
            val mode = SendMode.forRequest(WatchSettings.get(context).autoSync.value, manual, force, attempt = 0)
            if (mode == SendMode.Skip || (takeAlong && NoteSender.takeAlong())) return
            val request = OneTimeWorkRequestBuilder<SendWorker>()
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
                .setInputData(androidx.work.workDataOf(KEY_FORCE to force, KEY_MANUAL to manual))
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(UNIQUE_NAME, ExistingWorkPolicy.REPLACE, request)
        }
    }
}
