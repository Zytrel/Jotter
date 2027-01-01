package app.jotter.data

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Context
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.SystemClock
import androidx.core.app.NotificationCompat
import androidx.work.BackoffPolicy
import androidx.work.CoroutineWorker
import androidx.work.Constraints
import androidx.work.ExistingWorkPolicy
import androidx.work.ForegroundInfo
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.OutOfQuotaPolicy
import androidx.work.WorkManager
import androidx.work.WorkRequest
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import app.jotter.AppScreen
import app.jotter.R
import app.jotter.cloud.Connectivity
import app.jotter.speech.DraftTranscript
import app.jotter.speech.LocalSpeech
import app.jotter.core.BackgroundWait
import app.jotter.core.CloudFailure
import app.jotter.core.OutageWatch
import app.jotter.core.RunScope
import app.jotter.cloud.DriveManager
import app.jotter.widget.WidgetNotes
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * Processes recordings while the app is not on screen (from the watch, from a widget, from Drive, or left behind when the app was
 * closed): transcription and title by the cloud service, then the Drive sync. The work of the phone itself waits until the app is
 * opened: the audio edits (de-click/normalize/trim ..., see [OwedEdits]) and the transcription by its speech model, except for
 * short recordings with titles from the cloud ([app.jotter.core.CloudUse.early]). A recording it
 * has begun is finished, and this keeps the app running for it. While the app is on screen its view model does all of it, so this
 * stays out of the way.
 */
class WearProcessWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {

    override suspend fun getForegroundInfo(): ForegroundInfo {
        val nm = applicationContext.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(CHANNEL, applicationContext.getString(R.string.processing_channel), NotificationManager.IMPORTANCE_LOW))
        val n = NotificationCompat.Builder(applicationContext, CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_feather)
            .setContentTitle(applicationContext.getString(R.string.processing_notification))
            .setOngoing(true)
            .build()
        return if (Build.VERSION.SDK_INT >= 29) ForegroundInfo(NOTIFICATION_ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC) else ForegroundInfo(NOTIFICATION_ID, n)
    }

    override suspend fun doWork(): Result {
        if (AppScreen.visible) {
            // A Drive download or a delayed run may not have sent a recording event. Hand it to the visible app.
            if (!isLocal) _received.tryEmit(Unit)
            return Result.success()
        }
        // The list widgets show the new recording now, not only after its transcription and the Drive sync.
        if (!isRetry) runCatching { WidgetNotes.refresh(applicationContext) }
        // The app was left while it processes a recording, which can take minutes on the phone: Android gives a job in the foreground
        // the time for that, and still allows it right after the app was left.
        if (processLock.isLocked) runCatching { setForeground(getForegroundInfo()) }
        // The view model also lives while the app is minimized and reacts to [received] too: the lock keeps the two from
        // processing (and paying for) the same recording at once, and what is listed below is what the other one left.
        if (isLocal) {
            // Only what needs no network; the run for the rest is waiting for one.
            processLock.withLock { takeIn() }
            runCatching { WidgetNotes.refresh(applicationContext) }
            return Result.success()
        }
        return processLock.withLock {
            // Several recordings that waited for a network have a run each: the first one takes care of all of them.
            val queuedAt = inputData.getLong(QUEUED_AT, 0)
            if (queuedAt in 1..coveredUntil) return Result.success()
            process()
        }.also {
            WatchReturn.request(applicationContext)
            // No view model listed the folder after this run: the list widgets get the new state from here.
            runCatching { WidgetNotes.refresh(applicationContext) }
        }
    }

    /** Moves what waits in the inbox into the audio folder. */
    private fun takeIn() {
        val app = applicationContext as Application
        val settings = SettingsStore(app).load()
        if (!settings.folderSet) return
        val store = NoteStore(app, settings.folderUri).takeIf { it.available } ?: return
        runCatching { WearInbox(app).takeIn(store) }
    }

    /** Started without a condition beside the run that waits for a network (see [enqueue]). */
    private val isLocal get() = inputData.getBoolean(LOCAL, false)

    /** Started by [enqueueLater], after this many runs in a row that failed (0 = none, only a delay). */
    private val isLater get() = inputData.getBoolean(LATER, false)
    private val failedRuns get() = inputData.getInt(FAILED_RUNS, 0)

    /** Started by [retryLater]: recordings wait because the cloud service was away. */
    private val isRetry get() = inputData.getBoolean(RETRY, false)

    private suspend fun process(): Result {
        val app = applicationContext as Application
        val settings = SettingsStore(app).load()
        if (!settings.folderSet) return Result.success()   // the recording waits in the inbox until a folder is chosen
        val store = NoteStore(app, settings.folderUri).takeIf { it.available } ?: return Result.success()
        val began = SystemClock.elapsedRealtime()
        try {
            runCatching { setForeground(getForegroundInfo()) }   // may be refused (quota, background start): then it runs as plain work
            runCatching { WearInbox(app).takeIn(store) }
            var notes = store.list()
            // Something else may still be writing into the folder: those recordings wait for the next run.
            val waiting = store.stillWritten(notes)
            if (waiting.isNotEmpty()) enqueueLater(app, NoteStore.SETTLE_MS + 500, fromLater = isLater)
            val unread = UnreadTracker(app)
            unread.sync(settings.folderUri, notes.map { it.baseName })
            // With "Delete old recordings" on, what the clean-up takes next is not edited or transcribed first.
            val drive = DriveManager.get(app)
            val leave = waiting + OldCleaner.leaves(app, settings, notes, drive::recordedDates)

            // A recording that is stored while this run is busy gets a run of its own right after it.
            val scope = RunScope(notes.map { it.baseName })

            var looked = false   // Drive was synced in this run
            var worked = false   // something was done here since: it has to go up
            var offline = false   // a run that waits for the network syncs too
            if (settings.cloud.offScreen) {
                val pipeline = Pipeline(app, settings, SecretStore(app))
                val silent = store.silent.apply { keepOnly(notes) }
                // What is transcribed on the phone waits for the open app; without its key a recording waits, and shows as not processed.
                fun open() = notes.filter { (!it.named || it.transcript == null) && it.baseName !in leave && scope.covers(it.baseName, it.named) && it !in silent && pipeline.canRun(it, cloudOnly = true) }
                var pending = open()
                // Transcribed before, but the service could not write the title then. Not those of this run: it has just asked for them.
                var untitled = pipeline.owedTitles(store, leave)
                // A recording that went to Drive unfinished (the service was away then) may have got its title and transcript from
                // another device meanwhile: look there before it is its turn, so it is neither transcribed a second time nor left
                // with two names. Not for a title while new recordings wait: this sync would send those up as they were recorded.
                suspend fun lookAtDrive(next: List<Note>): Boolean {
                    if (looked || next.isEmpty() || !drive.enabled || !Connectivity.isOnline(app)) return false
                    if (drive.known().let { known -> next.none { it.fileName in known } }) return false
                    drive.sync(store, settings.trash, settings.keepsOriginalsInDrive)
                    looked = true
                    notes = store.list()
                    silent.keepOnly(notes)
                    // Those that were recorded meanwhile asked for that run themselves; those the sync just brought did not.
                    if (notes.any { !scope.covers(it.baseName, it.named) }) enqueue(app)
                    return true
                }
                if (lookAtDrive(pending)) pending = open()
                if ((pending + untitled).isNotEmpty() && !Connectivity.isOnline(app)) {
                    // That run syncs with Drive too, so the recordings go up finished. A sync now would fail just the same.
                    retryLater(app, CloudFailure.Offline, fromRetry = isRetry)
                    pending = emptyList()
                    untitled = emptyList()
                    offline = true
                }
                if ((pending + untitled).isNotEmpty()) {
                    worked = pending.isNotEmpty()
                    var failure: CloudFailure? = null
                    val outage = OutageWatch()
                    var changed = false   // a recording got new audio meanwhile: it gets its transcript in the next run
                    LocalSpeech.keepLoaded { for (note in pending) {
                        val why = try {
                            val outcome = pipeline.process(store, note, allowDeleteWithoutSpeech = !note.named, renameToTitle = !note.named, cloudOnly = true)
                            if (outcome is Outcome.Renamed && outcome.newBase != outcome.oldBase) unread.rename(outcome.oldBase, outcome.newBase)
                            if (outcome is Outcome.Changed && outcome.open) changed = true
                            if (pipeline.serviceWorked(outcome)) cloudWorks(app)
                            null
                        } catch (e: CancellationException) {
                            throw e
                        } catch (e: Exception) {
                            android.util.Log.w(TAG, "Transcribing ${note.fileName} failed: ${e.message}")   // the note shows as not processed
                            if (pipeline.onPhone) null else CloudFailure.of(e)   // nothing that failed on the phone gets better with a connection
                        } finally {
                            DraftTranscript.end()   // an app that was opened meanwhile shows the note as it is now
                        }
                        if (why?.passes == true) failure = why
                        if (!pipeline.onPhone && outage.endsRun(why)) break   // the service cannot be reached: the others wait for the retry
                    } }
                    if (!pipeline.titles.stopped) lookAtDrive(untitled)   // one that is gone or has its title now is left out by itself
                    for (note in untitled) {
                        if (pipeline.titles.stopped) break
                        val named = try { pipeline.giveTitle(store, note) } catch (e: Exception) {
                            android.util.Log.w(TAG, "Naming ${note.fileName} failed: ${e.message}")
                            null
                        } ?: continue
                        if (named.oldBase != named.newBase) unread.rename(named.oldBase, named.newBase)
                        cloudWorks(app)
                        worked = true
                    }
                    if (failure == null) failure = pipeline.titles.failure?.takeIf { it.passes }
                    failure?.let { retryLater(app, it, fromRetry = isRetry) }
                    if (changed) enqueue(app)
                    unread.sync(settings.folderUri, store.list().map { it.baseName })
                }
            }

            if (drive.enabled && !offline && (!looked || worked)) {
                val report = drive.sync(store, settings.trash, settings.keepsOriginalsInDrive)
                // A new recording may be among what the sync brought: it gets a run of its own.
                if ((report?.downloaded ?: 0) > 0 && settings.cloud.offScreen) enqueue(app)
            }
            coveredUntil = began
            return Result.success()
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            android.util.Log.w(TAG, "Background processing failed: ${e.message}")
            // Not Result.retry(): the recordings that come in after this one would wait behind it.
            enqueueLater(app, BackgroundWait.afterFailedRuns(failedRuns + 1), fromLater = isLater, failedRuns = failedRuns + 1)
            return Result.success()
        }
    }

    companion object {
        private const val TAG = "JotterWear"
        private const val CHANNEL = "processing"
        private const val NOTIFICATION_ID = 7202
        private const val UNIQUE = "wear-process"
        private const val UNIQUE_LOCAL = "wear-process-local"
        private const val UNIQUE_LATER = "wear-process-later"
        private const val UNIQUE_RETRY = "cloud-retry"
        private const val LATER = "later"
        private const val FAILED_RUNS = "failed_runs"
        private const val LOCAL = "local"
        private const val QUEUED_AT = "queued_at"
        private const val RETRY = "retry"
        private const val FAILURES = "failures"
        private const val OFFLINE_FAILURES = "offline_failures"

        private fun retryPrefs(context: Context) = context.getSharedPreferences("cloud_retry", Context.MODE_PRIVATE)

        /** The cloud service transcribed something: the waits start short again. */
        fun cloudWorks(context: Context) {
            val prefs = retryPrefs(context)
            if (prefs.getInt(FAILURES, 0) != 0 || prefs.getInt(OFFLINE_FAILURES, 0) != 0) {
                prefs.edit().putInt(FAILURES, 0).putInt(OFFLINE_FAILURES, 0).apply()
            }
        }

        /**
         * Recordings could not be transcribed because the cloud service is away for the moment ([why] passes): tries them again when
         * there is a connection, with growing waits while the service itself is in trouble, whether or not the app is open then.
         */
        fun retryLater(context: Context, why: CloudFailure, fromRetry: Boolean = false) {
            val prefs = retryPrefs(context)
            val minutes = if (why == CloudFailure.Offline) {
                if (!Connectivity.isOnline(context)) {
                    // Without a network the constraint below waits, and the next network starts with short waits again.
                    if (prefs.getInt(OFFLINE_FAILURES, 0) != 0) prefs.edit().putInt(OFFLINE_FAILURES, 0).apply()
                    // A retry that was started for a network and finds none waits a moment all the same, so that the two can
                    // never chase each other (as in [app.jotter.core.DriveRetry]).
                    if (fromRetry) 1L else 0L
                } else {
                    // A network that does not reach the service (no internet behind the Wi-Fi, a VPN the service refuses) can
                    // stay for hours: a try every ten minutes all night would cost battery for nothing.
                    val failures = prefs.getInt(OFFLINE_FAILURES, 0) + 1
                    prefs.edit().putInt(OFFLINE_FAILURES, failures).apply()
                    CloudFailure.offlineWaitMinutes(failures)
                }
            } else {
                val failures = prefs.getInt(FAILURES, 0) + 1
                prefs.edit().putInt(FAILURES, failures).apply()
                CloudFailure.waitMinutes(failures) ?: return
            }
            val request = OneTimeWorkRequestBuilder<WearProcessWorker>()
                .setInputData(workDataOf(RETRY to true))
                .setConstraints(CONNECTED)
                .apply {
                    if (minutes > 0) setInitialDelay(minutes, java.util.concurrent.TimeUnit.MINUTES)   // expedited work cannot be delayed
                    // The next network starts it, also while the phone sleeps.
                    else if (!fromRetry) setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST)
                }
                .build()
            // Replacing would cancel the retry that is running right now, so that one is followed instead.
            val policy = if (fromRetry) ExistingWorkPolicy.APPEND_OR_REPLACE else ExistingWorkPolicy.REPLACE
            WorkManager.getInstance(context).enqueueUniqueWork(UNIQUE_RETRY, policy, request)
        }

        private val _received = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
        /** A recording was stored while the app is open: the view model lists and processes it. */
        val received: SharedFlow<Unit> = _received.asSharedFlow()

        /** Call after a recording from the watch is stored. */
        fun onReceived(context: Context) {
            _received.tryEmit(Unit)
            if (!AppScreen.visible) enqueue(context.applicationContext)
        }

        /** View models that are alive (also with the app minimized): they list and process a recording made on this phone themselves. */
        @Volatile var viewModels = 0

        /**
         * Call after a recording made on this phone is stored. With the app off screen (recorded from a widget, or stopped in the
         * notification) this worker processes it; the view model of a minimized app only lists it, as Android soon stops that one
         * and takes its network away.
         */
        fun onRecorded(context: Context) {
            if (!AppScreen.visible) start(context)
        }

        /** Looks for recordings to process right now, unless the app is on screen. */
        fun start(context: Context) = enqueue(context.applicationContext)

        /**
         * The app, off screen, has moved a recording into the folder and leaves the rest to a run (its transcript, then Drive).
         * Call while holding [processLock]: the run that was asked for when the recording was stored begins after that and
         * covers this one, which is then left out (see [coveredUntil]). It only does something for a recording nobody asked a run for.
         */
        fun takeOver(context: Context) = enqueue(context.applicationContext, beside = false)

        /** One at a time between this worker and the view model. */
        val processLock = Mutex()

        /**
         * Another run after a while. Beside the queue of the new recordings, not in it: Android can put off a delayed run for a
         * long time while the phone sleeps, and a recording that comes in meanwhile must not wait for that.
         */
        private fun enqueueLater(context: Context, delayMs: Long, fromLater: Boolean, failedRuns: Int = 0) {
            val request = OneTimeWorkRequestBuilder<WearProcessWorker>()
                .setInputData(workDataOf(LATER to true, FAILED_RUNS to failedRuns))
                .setInitialDelay(delayMs, java.util.concurrent.TimeUnit.MILLISECONDS)
                .apply { if (needsNetwork(context)) setConstraints(CONNECTED) }
                .build()
            // Replacing would cancel such a run while it is busy, so that one is followed instead.
            val policy = if (fromLater) ExistingWorkPolicy.APPEND_OR_REPLACE else ExistingWorkPolicy.REPLACE
            WorkManager.getInstance(context).enqueueUniqueWork(UNIQUE_LATER, policy, request)
        }

        private val CONNECTED = Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()

        /**
         * What goes to a service or to Drive has to ask Android for the network: while the phone sleeps, and since Android 15 whenever
         * the app is off screen for more than a few seconds, a job without that condition can find none.
         */
        private fun needsNetwork(context: Context) =
            DriveManager.get(context.applicationContext as Application).enabled || SettingsStore(context).load().cloud.offScreen

        /** A run for the recordings that are there now; [beside]: with the small run for what cannot wait for a network. */
        private fun enqueue(context: Context, beside: Boolean = true) {
            val network = needsNetwork(context)
            val request = OneTimeWorkRequestBuilder<WearProcessWorker>()
                .setInputData(workDataOf(QUEUED_AT to SystemClock.elapsedRealtime()))
                .setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST)
                .apply { if (network) setConstraints(CONNECTED) }
                // After Android ended the app in the middle of a run: the recordings that came in since wait behind it, so not for long.
                .setBackoffCriteria(BackoffPolicy.LINEAR, WorkRequest.MIN_BACKOFF_MILLIS, java.util.concurrent.TimeUnit.MILLISECONDS)
                .build()
            // APPEND_OR_REPLACE: a recording that arrives during a run gets its own run afterwards.
            WorkManager.getInstance(context).enqueueUniqueWork(UNIQUE, ExistingWorkPolicy.APPEND_OR_REPLACE, request)
            // Not everything can wait for a network: the list widgets show the new recording now, and a recording the app has begun
            // to work on is finished (see [doWork]).
            if (beside && network && (processLock.isLocked || !Connectivity.isOnline(context))) {
                val local = OneTimeWorkRequestBuilder<WearProcessWorker>()
                    .setInputData(workDataOf(LOCAL to true))
                    .setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST)
                    .build()
                WorkManager.getInstance(context).enqueueUniqueWork(UNIQUE_LOCAL, ExistingWorkPolicy.APPEND_OR_REPLACE, local)
            }
        }

        /** When the last whole run began ([SystemClock.elapsedRealtime]): it saw every recording stored before that. */
        @Volatile private var coveredUntil = 0L
    }
}
