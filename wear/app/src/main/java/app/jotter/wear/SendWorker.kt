package app.jotter.wear

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import java.util.concurrent.TimeUnit

/**
 * Sends queued notes. While notes remain (phone unreachable, or sent and waiting for the ack) the work is retried
 * with exponential backoff; the ack or a reachable phone usually triggers it earlier.
 */
class SendWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        NoteStore.get(applicationContext).tidy()
        // With auto sync off, only the "Send now" button (manual) delivers notes.
        if (!inputData.getBoolean(KEY_MANUAL, false) && !WatchSettings.get(applicationContext).autoSync.value) {
            return Result.success()
        }
        return when (NoteSender(applicationContext).sendPending(force = inputData.getBoolean(KEY_FORCE, false))) {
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
         * "Auto sync" was just switched on: sends what is waiting now. Notes sent a moment ago and still waiting for the ack
         * are left alone. A pass that is already sending is not interrupted, or its note would go out twice.
         */
        fun sendWaiting(context: Context) {
            if (!NoteSender.isSending) enqueue(context, now = true, force = false)
        }

        /**
         * A recording was just finished: it goes out now. A pass that is sending is not stopped for it (the recording on its
         * way would start over); it takes the new one along when it is through. With auto sync off the note waits for "Send now".
         */
        fun sendNew(context: Context) {
            if (!WatchSettings.get(context).autoSync.value) return
            if (!NoteSender.takeAlong()) enqueue(context, now = true, force = false)
        }

        /** The phone came into reach: sends what is waiting, without stopping a pass that is already sending to it. */
        fun phoneReachable(context: Context) {
            if (!NoteSender.takeAlong()) enqueue(context, now = true)
        }

        /** Schedules a send pass; [now] replaces a pending retry so that the pass starts immediately. */
        fun enqueue(context: Context, now: Boolean = false, manual: Boolean = false, force: Boolean = now) {
            val request = OneTimeWorkRequestBuilder<SendWorker>()
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
                .setInputData(androidx.work.workDataOf(KEY_FORCE to force, KEY_MANUAL to manual))
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(
                UNIQUE_NAME,
                if (now) ExistingWorkPolicy.REPLACE else ExistingWorkPolicy.KEEP,
                request,
            )
        }
    }
}
