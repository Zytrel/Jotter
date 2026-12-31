package app.jotter.update

import android.app.Application
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.util.Log
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import app.jotter.BuildConfig
import app.jotter.R
import app.jotter.core.AppUpdate
import app.jotter.core.AppUpdates
import app.jotter.data.AudioEdits
import app.jotter.core.WearReplace
import app.jotter.core.WearUpdate
import app.jotter.core.WatchTransfer
import app.jotter.data.JotterSettings
import app.jotter.data.SettingsStore
import app.jotter.data.TransferWorker
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.CapabilityClient
import com.google.android.gms.wearable.ChannelIOException
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.io.File
import java.io.IOException
import java.util.concurrent.TimeUnit

data class WatchUpdateState(
    /** What the watch said last; null while no watch with a Jotter that can be updated from here has answered. */
    val watch: WearUpdate.Watch? = null,
    /** A newer version for it. */
    val found: AppUpdate? = null,
    val step: WatchStep? = null,
    val error: String? = null,
)

sealed interface WatchStep {
    data class Downloading(val percent: Int) : WatchStep
    data class Sending(val percent: Int) : WatchStep
    /** The watch has it and did not answer yet. */
    class Sent(val node: String, val noReply: Boolean = false) : WatchStep
}

/**
 * Brings a new version to the watch app: it is in the same GitHub release as the phone app, the phone downloads and checks it
 * and sends it over (docs/wear-protocol.md). Installing it is up to the watch, which waits until nothing is recorded there. A
 * watch that does not allow it keeps its version; the phone then says so once and sends that version no more by itself.
 */
class WatchUpdater private constructor(private val app: Application) {
    private val store = UpdateStore(app, "jotter_watch_update")
    private val updates = AppUpdates()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val folder = File(app.cacheDir, "update-watch")
    /** Held from the download to the end of the sending: one update at a time, they share [folder]. */
    private val sending = Mutex()
    private var job: Job? = null

    private val _state = MutableStateFlow(WatchUpdateState(watch = WearUpdate.parse(store.watch)))
    val state: StateFlow<WatchUpdateState> = _state.asStateFlow()

    private val settings: JotterSettings get() = SettingsStore(app).load()

    init { fitting() }

    /** What was found counts while it is newer than what the watch has and fits the channel. */
    private fun fitting(): AppUpdate? {
        val watch = _state.value.watch
        val found = store.found?.takeIf { it.channel <= settings.updateChannel && watch?.olderThan(it) == true }
        _state.update { it.copy(found = found) }
        return found
    }

    /** The newest watch app of the releases, from the same check as the phone's own. */
    internal fun released(update: AppUpdate?) {
        if (update?.tag != store.found?.tag) store.tries = 0
        store.found = update
        fitting()
        if (update != null) ask()
    }

    internal fun settingsChanged() { fitting() }

    /** The app came on screen: a watch that was out of reach at the last check may be there now. */
    internal fun shown() {
        if (store.found != null && AppUpdates.due(store.lastCheck, System.currentTimeMillis(), ASK_MS)) ask()
    }

    /** Asks the watches in reach for their version; the answer comes to [heard]. */
    fun ask() {
        if (!AppUpdater.AVAILABLE) return
        store.lastCheck = System.currentTimeMillis()
        scope.launch {
            runCatching { for (node in watches()) Tasks.await(Wearable.getMessageClient(app).sendMessage(node, WearUpdate.ASK_PATH, ByteArray(0)), 10, TimeUnit.SECONDS) }
                .onFailure { Log.i(TAG, "No watch to ask: ${it.message}") }
        }
    }

    private fun watches(): Set<String> = Tasks.await(
        Wearable.getCapabilityClient(app).getCapability(WearReplace.WATCH_CAPABILITY, CapabilityClient.FILTER_REACHABLE), 10, TimeUnit.SECONDS,
    ).nodes.mapTo(HashSet()) { it.id }

    /** A watch says which version it is and how far an update is. */
    fun heard(node: String, payload: String) {
        if (!AppUpdater.AVAILABLE) return
        val watch = WearUpdate.parse(payload) ?: return
        store.watch = payload
        store.node = node
        _state.update { it.copy(watch = watch, step = it.step.takeUnless { s -> s is WatchStep.Sent && s.node == node }) }
        val found = fitting()
        if (found == null) { UpdateNotes.clearWatch(app); return }
        if (sending.isLocked) return
        when {
            watch.stage == WearUpdate.Stage.Blocked && watch.knows(found) -> tell(found, app.getString(R.string.watch_update_blocked))
            watch.stage == WearUpdate.Stage.Failed && watch.knows(found) -> tell(found, app.getString(R.string.watch_update_failed, watch.why))
            watch.knows(found) -> { }   // the watch tells the user itself
            quietly(found, watch) -> WatchUpdateWorker.enqueue(app)
            else -> tell(found, app.getString(R.string.watch_update_tap))
        }
    }

    private fun quietly(found: AppUpdate, watch: WearUpdate.Watch, s: JotterSettings = settings) =
        !BuildConfig.DEBUG && !watch.debug && AppUpdater.QUIET_POSSIBLE && s.checkForUpdates && s.autoUpdate && found.installable && store.needsTap != found.tag

    /** Once per version, and not while the phone app itself is to be updated: that is said first. */
    private fun tell(found: AppUpdate, text: String) {
        val s = settings
        if (!s.checkForUpdates || !s.updatePopup || store.notified == found.tag || AppUpdater.get(app).state.value.found != null) return
        store.notified = found.tag
        UpdateNotes.watch(app, found.version, text)
    }

    /** "Update watch". */
    fun sendNow() {
        val found = _state.value.found ?: return
        start {
            send(found.version, download(found) { !isActive }, asked = true) { !isActive }
        }
    }

    private fun download(found: AppUpdate, cancelled: () -> Boolean): File {
        _state.update { it.copy(step = WatchStep.Downloading(0)) }
        val file = updates.download(found, folder, cancelled) { percent -> _state.update { it.copy(step = WatchStep.Downloading(percent)) } }
        val info = app.packageManager.getPackageArchiveInfo(file.path, PackageManager.GET_CONFIGURATIONS)
        val watch = info?.reqFeatures.orEmpty().any { it.name == PackageManager.FEATURE_WATCH }
        if (info == null || info.packageName != app.packageName || !found.matchesApk(info.versionName, watch, forWatch = true)) {
            file.delete()
            throw IOException(app.getString(R.string.update_wrong_asset))
        }
        return file
    }

    /** Sends a watch app the user picked, for a version that is not on GitHub. The watch only takes one with the same signature. */
    fun sendFile(uri: Uri) = start {
        folder.deleteRecursively()
        folder.mkdirs()
        val file = File(folder, "picked.apk")
        try {
            (app.contentResolver.openInputStream(uri) ?: throw IOException(app.getString(R.string.watch_update_not_app))).use { input -> file.outputStream().use { input.copyTo(it) } }
            val info = app.packageManager.getPackageArchiveInfo(file.path, PackageManager.GET_CONFIGURATIONS)
            if (info?.packageName != app.packageName || info.reqFeatures.orEmpty().none { it.name == PackageManager.FEATURE_WATCH }) throw IOException(app.getString(R.string.watch_update_not_app))
            send(info.versionName.orEmpty(), file, asked = true) { !isActive }
        } finally {
            file.delete()
        }
    }

    private fun start(work: suspend CoroutineScope.() -> Unit) {
        if (job?.isActive == true || sending.isLocked) return
        _state.update { it.copy(error = null) }
        job = scope.launch {
            try {
                // Goes on when the user leaves the app meanwhile.
                sending.withLock { TransferWorker.awake(app) { work() } }
            } catch (e: CancellationException) {
                // Play Services can cancel its own task even when nobody tapped Cancel in Jotter.
                if (isActive) _state.update { it.copy(step = null, error = app.getString(R.string.watch_update_unreachable)) }
                throw e
            } catch (e: Exception) {
                Log.w(TAG, "Updating the watch failed: ${e.message}")
                // "Cancel" is no error.
                _state.update { it.copy(step = null, error = if (isActive) e.message ?: e.javaClass.simpleName else null) }
            }
        }
    }

    fun cancel() {
        job?.cancel()
        WatchUpdateWorker.cancel(app)   // the page shows an automatic update too
        _state.update { it.copy(step = null) }
    }

    /** Call while holding [sending]. */
    private fun send(version: String, file: File, asked: Boolean, cancelled: () -> Boolean) {
        val updater = AppUpdater.get(app)
        updater.hold(HOLD, true)
        try {
            _state.update { it.copy(step = WatchStep.Sending(0)) }
            val node = store.node.takeIf { runCatching { it in watches() }.getOrDefault(false) } ?: throw Unreachable(app.getString(R.string.watch_update_unreachable))
            val size = file.length()
            val header = WearUpdate.header(version, size, AudioEdits.sha256(file), asked)
            val channels = Wearable.getChannelClient(app)
            if (cancelled()) throw IOException("cancelled")
            // What the watch said before it can have the whole file is not about this transfer, unless it refuses the file.
            val before = _state.value.watch
            var early = before
            val opening = channels.openChannel(node, WearUpdate.PATH)
            val channel = try {
                // A cancelled attempt should free the sender even if Play Services is still opening the channel.
                val ready = java.util.concurrent.CountDownLatch(1)
                opening.addOnCompleteListener { ready.countDown() }
                val start = System.nanoTime()
                while (!opening.isComplete) {
                    if (cancelled()) throw IOException("cancelled")
                    if (System.nanoTime() - start >= TimeUnit.SECONDS.toNanos(30)) throw java.util.concurrent.TimeoutException()
                    ready.await(250, TimeUnit.MILLISECONDS)
                }
                Tasks.await(opening)
            } catch (e: Exception) {
                opening.addOnSuccessListener { channels.close(it) }   // opened after the timeout
                throw e
            }
            try {
                file.inputStream().use { input ->
                    WatchTransfer.send(header, input, size,
                        open = { Tasks.await(channels.getOutputStream(channel), 30, TimeUnit.SECONDS) },
                        cancelled = cancelled,
                        progress = { percent ->
                            if (percent < 99) early = _state.value.watch
                            _state.update { if (it.step is WatchStep.Sending) it.copy(step = WatchStep.Sending(percent)) else it }
                        })
                }
            } catch (e: IOException) {
                // The watch refuses a file by closing the channel, and says why (no room, for example): that is what is shown.
                val watch = _state.value.watch
                if (cancelled() || watch === before || watch?.stage != WearUpdate.Stage.Failed || watch?.next != version) {
                    // The channel went away in the middle of the file. The reason says who ended it (ChannelClient.ChannelCallback).
                    val cut = e.cause as? ChannelIOException ?: throw e
                    Log.w(TAG, "Channel to the watch closed after ${(_state.value.step as? WatchStep.Sending)?.percent} %, reason ${cut.closeReason}, code ${cut.appSpecificErrorCode}")
                    throw IOException(app.getString(R.string.watch_update_cut, cut.closeReason), e)
                }
                _state.update { it.copy(step = null) }
                return
            } finally {
                // In particular, break a blocked write on timeout or Cancel without waiting on the same connection.
                runCatching { channels.close(channel) }
            }
            if (cancelled()) return
            // The watch can answer before the output stream finishes closing. Do not cover that answer with "Waiting".
            val sent = WatchStep.Sent(node)
            _state.update {
                // Not by the version alone: a build picked as a file often has the version name the watch already runs.
                val answered = it.watch !== early && (it.watch?.next == version || it.watch?.version == version && early?.version != version)
                if (it.step is WatchStep.Sending) it.copy(step = if (answered) null else sent) else it
            }
            if (_state.value.step === sent) scope.launch {
                delay(5_000)
                if (_state.value.step !== sent) return@launch
                ask()
                delay(30_000)
                _state.update { if (it.step === sent) it.copy(step = WatchStep.Sent(node, noReply = true)) else it }
            }
        } catch (e: java.util.concurrent.TimeoutException) {
            throw IOException(app.getString(R.string.watch_update_timeout), e)
        } finally {
            updater.hold(HOLD, false)
        }
    }

    private class Unreachable(message: String) : IOException(message)

    /** The automatic update. True: try again later. */
    internal fun sendQuietly(cancelled: () -> Boolean): Boolean {
        val watch = _state.value.watch ?: return false
        val found = fitting() ?: return false
        if (watch.knows(found) || !quietly(found, watch) || !sending.tryLock()) return false
        try { return sendQuietly(found, cancelled) } finally { sending.unlock() }
    }

    private fun sendQuietly(found: AppUpdate, cancelled: () -> Boolean): Boolean {
        if (store.tries >= MAX_TRIES) {   // not again and again
            store.needsTap = found.tag
            tell(found, app.getString(R.string.watch_update_tap))
            return false
        }
        store.tries++
        return try {
            val file = download(found, cancelled)
            // A long download can outlive the release, the watch's request or the user's permission.
            val watch = _state.value.watch
            if (cancelled() || watch == null || fitting() != found || watch.knows(found) || !quietly(found, watch)) {
                _state.update { it.copy(step = null) }
                return false
            }
            send(found.version, file, asked = false, cancelled)
            false
        } catch (e: IOException) {
            failed(e)
        } catch (e: java.util.concurrent.ExecutionException) {
            failed(e)
        } catch (e: java.util.concurrent.TimeoutException) {
            failed(e)
        } catch (e: Exception) {
            _state.update { it.copy(step = null) }   // nothing goes on any more
            throw e
        }
    }

    private fun failed(e: Exception): Boolean {
        Log.w(TAG, "Updating the watch failed: ${e.message}")
        _state.update { it.copy(step = null) }
        if (e !is Unreachable) return true
        store.tries--   // out of reach is no failure; it is asked again when the app is opened, or with the next check
        return false
    }

    companion object {
        private const val TAG = "JotterUpdate"
        private const val HOLD = "watch"
        private const val MAX_TRIES = 3L
        private const val ASK_MS = 60 * 60 * 1000L

        @Volatile private var instance: WatchUpdater? = null
        fun get(context: Context): WatchUpdater = instance ?: synchronized(this) {
            instance ?: WatchUpdater(context.applicationContext as Application).also { instance = it }
        }
    }
}

/** Downloads the watch app and sends it over, while nobody waits for it. */
class WatchUpdateWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result =
        if (AppUpdater.AVAILABLE && WatchUpdater.get(applicationContext).sendQuietly { isStopped }) Result.retry() else Result.success()

    companion object {
        fun enqueue(context: Context) {
            val request = OneTimeWorkRequestBuilder<WatchUpdateWorker>()
                .setBackoffCriteria(BackoffPolicy.LINEAR, 30, TimeUnit.MINUTES)
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.UNMETERED).build())
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(WORK, ExistingWorkPolicy.KEEP, request)
        }

        fun cancel(context: Context) { WorkManager.getInstance(context).cancelUniqueWork(WORK) }

        private const val WORK = "update-watch"
    }
}
