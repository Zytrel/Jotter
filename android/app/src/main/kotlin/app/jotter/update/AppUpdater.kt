package app.jotter.update

import android.app.Application
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.util.Log
import androidx.core.content.pm.PackageInfoCompat
import app.jotter.BuildConfig
import app.jotter.R
import app.jotter.audio.Recorder
import app.jotter.core.AppUpdate
import app.jotter.core.AppUpdates
import app.jotter.data.JotterSettings
import app.jotter.data.SettingsStore
import app.jotter.AppScreen
import app.jotter.data.WearProcessWorker
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap

data class UpdateState(
    /** The newer version there is, as far as the last check knows. */
    val found: AppUpdate? = null,
    val checking: Boolean = false,
    /** The last check by hand found nothing newer. */
    val upToDate: Boolean = false,
    /** Why the last check by hand failed. */
    val checkError: String? = null,
    /** The popup about [found] is open. */
    val offer: Boolean = false,
    val step: InstallStep? = null,
    /** Why the installation failed. */
    val installError: String? = null,
)

/** An installation the user asked for. */
sealed interface InstallStep {
    data class Downloading(val percent: Int) : InstallStep
    /** A recording is being processed; that is not cut off. */
    data object Waiting : InstallStep
    data object Installing : InstallStep
}

/**
 * Keeps the app up to date from the GitHub releases, like the Windows app. Android sets the limits: the user has to allow Jotter
 * to install apps once, and only from Android 12 on may it update itself without asking each time. The app ends for an update
 * and does not come back by itself, so an automatic one waits until the app is not on screen and nothing is going on.
 *
 * Everything about it is in this package, `ui/UpdatesSettings.kt` and `src/selfUpdate`; see jotter.selfUpdate in gradle.properties.
 */
class AppUpdater private constructor(private val app: Application) {
    private val store = UpdateStore(app)
    private val updates = AppUpdates()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val folder = File(app.cacheDir, "update")
    @Volatile private var installJob: Job? = null
    /** One download at a time: they share [folder], and each removes what the other has written there. */
    private val downloading = Mutex()
    /** What must not be cut off by an update, by name (see [hold]). */
    private val holds = ConcurrentHashMap.newKeySet<String>()

    private val _state = MutableStateFlow(UpdateState())
    val state: StateFlow<UpdateState> = _state.asStateFlow()

    private val settings: JotterSettings get() = SettingsStore(app).load()
    private val onScreen get() = AppScreen.visible

    init { if (AVAILABLE) keepIfFitting() }

    /** Android lets Jotter install apps: the user allowed it in the system settings. */
    fun mayInstall() = AVAILABLE && app.packageManager.canRequestPackageInstalls()

    /** The system page where the user allows it. */
    fun permissionIntent() = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${app.packageName}"))

    /** Marks something that an update would destroy (typed text that is not saved, a recording being played). */
    fun hold(what: String, on: Boolean) { if (on) holds.add(what) else holds.remove(what) }

    /** Whether [found] is installed without asking, as soon as the app is out of the way. */
    fun quietly(found: AppUpdate, s: JotterSettings = settings) =
        !BuildConfig.DEBUG && QUIET_POSSIBLE && s.checkForUpdates && s.autoUpdate && found.channel <= s.updateChannel &&
            found.installable && store.needsTap != found.tag && mayInstall()

    /** A kept find counts only while it is newer than this version (it may have been installed by hand) and fits the channel. */
    private fun keepIfFitting() {
        val kept = store.found?.takeIf { it.isNewerThan(BuildConfig.VERSION_NAME) && it.channel <= settings.updateChannel }
        if (kept == null && store.found != null) store.found = null
        _state.update { it.copy(found = kept, offer = it.offer && kept != null) }
    }

    /** The options changed, or the app started. */
    fun settingsChanged() {
        if (!AVAILABLE) return
        keepIfFitting()
        WatchUpdater.get(app).settingsChanged()
        _state.update { it.copy(upToDate = false, checkError = null) }
        UpdateWorker.schedule(app, settings.checkForUpdates)
    }

    /** The app came on screen: goes on with an installation Android had to allow first, or looks for a new version when a day has passed. */
    fun shown() {
        if (!AVAILABLE) return
        UpdateWorker.schedule(app, settings.checkForUpdates)
        WatchUpdater.get(app).shown()
        val wanted = System.currentTimeMillis() - store.wantedAt in 0..WANTED_MS
        if (store.wantedAt != 0L) store.wantedAt = 0
        if (wanted && mayInstall() && _state.value.found != null) { installNow(); return }
        scope.launch {
            if (settings.checkForUpdates && AppUpdates.due(store.lastCheck, System.currentTimeMillis())) runCatching { look() }
            offer()
        }
    }

    /** The app left the screen: the moment for an update that installs itself. */
    fun left() {
        if (!AVAILABLE) return
        _state.value.found?.let { if (quietly(it)) UpdateWorker.install(app) }
    }

    /** "Check now": ignores the daily limit and only shows the result in the settings. */
    fun checkNow() {
        if (!AVAILABLE || _state.value.checking) return
        _state.update { it.copy(checking = true, upToDate = false, checkError = null) }
        scope.launch {
            val result = runCatching { look() }
            _state.update {
                it.copy(checking = false, upToDate = result.isSuccess && result.getOrNull() == null, checkError = result.exceptionOrNull()?.let(::reason))
            }
        }
    }

    /** One request to GitHub; what it finds is kept. */
    internal suspend fun look(): AppUpdate? = withContext(Dispatchers.IO) {
        val channel = settings.updateChannel
        val (found, watch) = updates.check(BuildConfig.VERSION_NAME, channel)
        if (channel != settings.updateChannel) return@withContext found   // changed meanwhile: the answer is for the old one
        store.lastCheck = System.currentTimeMillis()
        if (found?.tag != store.found?.tag) { store.offeredAt = 0; store.foundAt = System.currentTimeMillis() }
        store.found = found
        _state.update { it.copy(found = found, offer = it.offer && found != null) }
        WatchUpdater.get(app).released(watch)
        found
    }

    /** Opens the popup, unless the version installs itself, was dismissed, or was offered less than a day ago ("Later"). */
    private fun offer() {
        val found = _state.value.found ?: return
        val s = settings
        if (!onScreen || !s.checkForUpdates || !s.updatePopup || store.dismissed == found.tag || _state.value.step != null) return
        // It installs itself, unless the phone was never on Wi-Fi with the app closed.
        if (quietly(found, s) && !AppUpdates.due(store.foundAt, System.currentTimeMillis(), QUIET_DAYS * AppUpdates.DAY_MS)) return
        if (!AppUpdates.due(store.offeredAt, System.currentTimeMillis())) return
        store.offeredAt = System.currentTimeMillis()
        UpdateNotes.clear(app)
        _state.update { it.copy(offer = true) }
    }

    /** What a check in the background leads to: the installation, or a notification (once per version). */
    internal fun announce(found: AppUpdate) {
        val s = settings
        if (quietly(found, s)) { if (!onScreen) UpdateWorker.install(app); return }
        if (onScreen) { offer(); return }
        if (!s.updatePopup || store.dismissed == found.tag || store.notified == found.tag) return
        store.notified = found.tag
        UpdateNotes.available(app, found.version)
    }

    fun closeOffer(dontShowAgain: Boolean) {
        if (dontShowAgain) _state.value.found?.let { store.dismissed = it.tag }
        _state.update { it.copy(offer = false) }
    }

    /** "Update now". Without Android's permission this only notes the wish; [shown] goes on once it is there. */
    fun installNow() {
        val found = _state.value.found ?: return
        if (BuildConfig.DEBUG || !found.installable || installJob?.isActive == true) return
        if (!mayInstall()) {
            store.wantedAt = System.currentTimeMillis()
            _state.update { it.copy(offer = false) }
            return
        }
        UpdateWorker.cancelInstall(app)
        _state.update { it.copy(offer = false, installError = null, step = InstallStep.Downloading(0)) }
        installJob = scope.launch {
            try {
                val file = download(found, { !isActive }) { percent -> _state.update { if (it.step is InstallStep.Downloading) it.copy(step = InstallStep.Downloading(percent)) else it } }
                if (WearProcessWorker.processLock.isLocked) _state.update { it.copy(step = InstallStep.Waiting) }
                WearProcessWorker.processLock.withLock {
                    if (Recorder.state.value.active || Recorder.inUse.isNotEmpty()) throw IOException(app.getString(R.string.update_recording))
                    if (UNSAVED in holds) throw IOException(app.getString(R.string.update_unsaved))
                    _state.update { it.copy(step = InstallStep.Installing) }
                    store.installing = found.tag
                    commit(found, file, asked = true)
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (isActive) failed(e)
            }
        }
    }

    fun cancelInstall() {
        installJob?.cancel()
        abandonSessions()
        store.installing = ""
        _state.update { it.copy(step = null) }
    }

    fun closeError() = _state.update { it.copy(installError = null) }

    private fun failed(e: Throwable) {
        Log.w(TAG, "Update failed: ${e.message}")
        store.installing = ""
        _state.update { it.copy(step = null, installError = reason(e)) }
    }

    private fun reason(e: Throwable) = when (e) {
        is java.net.UnknownHostException -> app.getString(R.string.update_offline)
        else -> e.message ?: e.javaClass.simpleName
    }

    internal enum class Quiet { Done, Busy, Failed }

    /** The automatic installation; ends the app when it works. [cancelled]: the worker was stopped. */
    internal suspend fun installQuietly(cancelled: () -> Boolean): Quiet {
        keepIfFitting()
        val found = _state.value.found ?: return Quiet.Done
        if (!quietly(found)) { announce(found); return Quiet.Done }
        if (onScreen) return Quiet.Done   // asked for again when the app leaves the screen
        if (installJob?.isActive == true || busy()) return Quiet.Busy   // the user's own "Update now" goes on
        val file = try { download(found, cancelled) { } } catch (e: IOException) {
            Log.w(TAG, "Downloading the update failed: ${e.message}")
            return Quiet.Failed
        }
        // The user may have changed channels, disabled automatic updates or taken over during the download.
        if (cancelled() || onScreen || installJob?.isActive == true || found != _state.value.found || !quietly(found)) return Quiet.Done
        if (busy() || !WearProcessWorker.processLock.tryLock()) return Quiet.Busy
        try { commit(found, file, asked = false) } catch (e: Exception) {
            Log.w(TAG, "Installing the update failed: ${e.message}")
            refused(found.tag)
        } finally { WearProcessWorker.processLock.unlock() }
        return Quiet.Done
    }

    /** Something runs that an update would cut off. */
    private fun busy() = holds.isNotEmpty() || Recorder.state.value.active || Recorder.inUse.isNotEmpty() || WearProcessWorker.processLock.isLocked

    private suspend fun download(found: AppUpdate, cancelled: () -> Boolean, progress: (Int) -> Unit) = withContext(Dispatchers.IO) {
        downloading.withLock { updates.download(found, folder, cancelled, progress) }
    }

    /** Hands the app to Android, which checks that it is signed with the same key. The answer comes to [UpdateReceiver]. */
    private suspend fun commit(found: AppUpdate, file: File, asked: Boolean) = withContext(Dispatchers.IO) {
        val manager = app.packageManager
        val next = manager.getPackageArchiveInfo(file.path, PackageManager.GET_CONFIGURATIONS)
        val mine = PackageInfoCompat.getLongVersionCode(manager.getPackageInfo(app.packageName, 0))
        // Android would refuse it too, but only after asking the user.
        if (next == null || next.packageName != app.packageName || PackageInfoCompat.getLongVersionCode(next) <= mine) {
            file.delete()
            throw IOException(app.getString(R.string.update_unfit))
        }
        val watch = next.reqFeatures.orEmpty().any { it.name == PackageManager.FEATURE_WATCH }
        if (!found.matchesApk(next.versionName, watch, forWatch = false)) {
            file.delete()
            throw IOException(app.getString(R.string.update_wrong_asset))
        }
        abandonSessions()   // what an earlier try left behind
        val installer = manager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(app.packageName)
            setSize(file.length())
            if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        }
        val id = installer.createSession(params)
        try {
            installer.openSession(id).use { session ->
                session.openWrite("jotter.apk", 0, file.length()).use { out ->
                    file.inputStream().use { it.copyTo(out) }
                    session.fsync(out)
                }
                // Android adds its answer to the intent, so it must be mutable; it only ever goes to our own receiver.
                val flags = PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
                val answer = Intent(app, UpdateReceiver::class.java).setAction(UpdateReceiver.ACTION_STATUS)
                    .putExtra(UpdateReceiver.TAG, found.tag).putExtra(UpdateReceiver.ASKED, asked)
                session.commit(PendingIntent.getBroadcast(app, 0, answer, flags).intentSender)
            }
        } catch (e: Exception) {
            runCatching { installer.abandonSession(id) }
            throw e
        }
    }

    private fun abandonSessions() {
        val installer = app.packageManager.packageInstaller
        runCatching { installer.mySessions.forEach { s -> runCatching { installer.abandonSession(s.sessionId) } } }
    }

    /** Android wants a confirmation. With the app on screen it is asked for right away, otherwise the user is told. */
    internal fun confirm(tag: String, asked: Boolean, question: Intent?) {
        if (asked && onScreen && question != null) {
            val shown = runCatching { app.startActivity(question.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
            if (shown.isSuccess) return
        }
        abandonSessions()
        _state.update { it.copy(step = null) }
        refused(tag)
    }

    /** The installation ended without an update. */
    internal fun ended(tag: String, asked: Boolean, status: Int, message: String?) {
        Log.w(TAG, "Android did not install the update: $status $message")
        store.installing = ""
        if (!asked) { refused(tag); return }
        val why = when (status) {
            PackageInstaller.STATUS_FAILURE_ABORTED -> null   // "Cancel" in Android's question
            PackageInstaller.STATUS_FAILURE_CONFLICT, PackageInstaller.STATUS_FAILURE_INCOMPATIBLE -> app.getString(R.string.update_unfit)
            PackageInstaller.STATUS_FAILURE_STORAGE -> app.getString(R.string.update_no_space)
            else -> message ?: "Android $status"
        }
        _state.update { it.copy(step = null, installError = why) }
    }

    /** This version does not install itself: from now on it is offered like without the automatic installation. */
    private fun refused(tag: String) {
        store.needsTap = tag
        store.offeredAt = 0
        store.notified = ""
        _state.value.found?.takeIf { it.tag == tag }?.let(::announce)
    }

    /** This is the new version, started right after it was installed. */
    internal fun replaced() {
        folder.deleteRecursively()
        val asked = store.installing.isNotEmpty()
        store.installing = ""
        store.needsTap = ""
        keepIfFitting()
        if (asked) UpdateNotes.done(app, BuildConfig.VERSION_NAME) else UpdateNotes.clear(app)
    }

    companion object {
        private const val TAG = "JotterUpdate"
        /** How long after "Update now" the way through the system settings may take. */
        private const val WANTED_MS = 10 * 60 * 1000L
        /** So long a version that installs itself is not mentioned. */
        private const val QUIET_DAYS = 3
        /** Name for [hold]: typed text that is not saved. */
        const val UNSAVED = "unsaved"
        const val PLAYING = "playing"

        /** Whether this build updates itself at all. */
        val AVAILABLE = BuildConfig.SELF_UPDATE
        /** An app may update itself without asking since Android 12. */
        val QUIET_POSSIBLE = Build.VERSION.SDK_INT >= 31

        @Volatile private var instance: AppUpdater? = null
        fun get(context: Context): AppUpdater = instance ?: synchronized(this) {
            instance ?: AppUpdater(context.applicationContext as Application).also { instance = it }
        }
    }
}
