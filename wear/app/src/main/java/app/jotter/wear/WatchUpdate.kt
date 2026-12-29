package app.jotter.wear

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.content.IntentCompat
import androidx.work.BackoffPolicy
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.CapabilityClient
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.json.JSONObject
import java.io.File
import java.io.InputStream
import java.util.concurrent.TimeUnit

/** The header line of a new version of this app that comes from the phone (docs/wear-protocol.md). */
internal data class UpdateHeader(val version: String, val size: Long, val sha256: String, val asked: Boolean) {
    companion object {
        private const val MAX_SIZE = 200L * 1024 * 1024
        private val VERSION = Regex("""[0-9A-Za-z.+\-]{1,40}""")
        private val HASH = Regex("[0-9A-Fa-f]{64}")

        /** Null for another version of the protocol or anything odd. */
        fun parse(line: String): UpdateHeader? = runCatching {
            val o = JSONObject(line)
            UpdateHeader(o.getString("version"), o.getLong("size"), o.getString("sha256"), o.optBoolean("asked"))
                .takeIf { o.getInt("v") == 1 && VERSION.matches(it.version) && HASH.matches(it.sha256) && it.size in 1..MAX_SIZE }
        }.getOrNull()
    }
}

/** What to do now with a new version that is on the watch. */
internal enum class UpdateStep {
    Install,
    /** Something is going on; tried again later. */
    Later,
    /** The user has to tap: Android wants to be asked, or does not let Jotter install yet. */
    Ask;

    companion object {
        /**
         * An installation ends the app. So never while something is recorded or transferred ([busy]) or a recording has not
         * reached the phone yet ([unsent]), and by itself only while the app is not on screen. [tapped]: by the user, here.
         */
        fun next(busy: Boolean, unsent: Boolean, allowed: Boolean, quiet: Boolean, visible: Boolean, tapped: Boolean) = when {
            busy || unsent -> Later
            !allowed -> Ask
            tapped -> Install
            !quiet -> Ask
            visible -> Later
            else -> Install
        }
    }
}

/**
 * Installs a new version of this app that the phone sends. The phone finds it on GitHub and checks it; here Android checks that
 * it is signed with the same key. Whether a watch lets an app install anything is up to its maker. When it does not, this
 * version simply stays, and the phone app says so.
 *
 * Left out of a build with jotter.selfUpdate=false (gradle.properties): then the phone gets no answer and sends nothing.
 */
class WatchUpdate private constructor(private val app: Context) {
    enum class Stage(val id: String) {
        None(""), Waiting("waiting"), Ask("ask"), Blocked("blocked"), Failed("failed"),
        /** Only while it runs, never kept. */
        Installing("waiting"),
    }

    /** [version] is on the watch. [unsent]: recordings that wait for the phone hold it back. [why]: Android's reason for a failure. */
    data class State(val stage: Stage = Stage.None, val version: String = "", val why: String = "", val unsent: Boolean = false)

    private val prefs = app.getSharedPreferences("update", Context.MODE_PRIVATE)
    private val folder = File(app.filesDir, "update")
    private val apk = File(folder, "jotter.apk")
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val _state = MutableStateFlow(kept())
    val state: StateFlow<State> = _state

    @Volatile private var visible = false
    @Volatile private var receiving = false
    /** Guards the moment of the installation against the start of a recording. */
    private val gate = Any()
    /** When the app was handed to Android to install; 0 = not now. */
    private var installingAt = 0L
    /** Android's question is open on the watch. */
    private var asking = false
    /** A recording is about to start or running since a moment. */
    private var recordingAt = 0L

    private fun kept(): State {
        val stage = Stage.entries.firstOrNull { it.name == prefs.getString("stage", null) } ?: Stage.None
        return if (!AVAILABLE || stage == Stage.None) State() else State(stage, prefs.getString("version", null).orEmpty(), prefs.getString("why", null).orEmpty())
    }

    private fun set(next: State) {
        _state.value = next
        val stage = if (next.stage == Stage.Installing) Stage.Waiting else next.stage
        prefs.edit().putString("stage", stage.name).putString("version", next.version).putString("why", next.why).commit()
    }

    private fun mayInstall() = app.packageManager.canRequestPackageInstalls()

    fun shown() { visible = true }

    /** The app left the screen: the moment for an update that waits. */
    fun hidden() {
        visible = false
        nudge()
    }

    /** What the update waited for may be over (the app was left, a recording reached the phone): looks soon, not at the next try. */
    fun nudge() {
        if (AVAILABLE && _state.value.stage == Stage.Waiting) UpdateInstallWorker.enqueue(app, ExistingWorkPolicy.REPLACE)
    }

    /** Back in the app: goes on when the user has just allowed Jotter to install. */
    fun resumed() {
        if (!AVAILABLE) return
        if (synchronized(gate) { asking }) scope.launch {
            // Back from Android's question. Confirmed, the new version is there soon; left without an answer, it stays open here.
            delay(ANSWER_MS)
            val left = synchronized(gate) { asking.also { asking = false } }
            if (left && _state.value.stage == Stage.Installing) { set(_state.value.copy(stage = Stage.Ask)); report() }
        }
        val wantedAt = prefs.getLong("wantedAt", 0)
        if (wantedAt == 0L) return
        prefs.edit().remove("wantedAt").commit()
        if (mayInstall() && System.currentTimeMillis() - wantedAt in 0..WANTED_MS) install()
    }

    /** The phone sends the app: the header line and the file. Blocks; call from the listener service. */
    fun receive(input: InputStream) {
        if (!AVAILABLE) return
        val header = readHeaderLine(input)?.let(UpdateHeader::parse) ?: return
        synchronized(gate) {
            if (receiving || installing()) return
            receiving = true
        }
        try {
            abandon()
            folder.deleteRecursively()
            folder.mkdirs()
            set(State())
            // The file, Android's copy of it and the installed app.
            if (folder.usableSpace < header.size * 3) { fail(header.version, app.getString(R.string.update_no_space)); return }
            val part = File(folder, "jotter.part")
            val complete = try { receiveFile(input, part, header.size, header.sha256) && part.renameTo(apk) } finally { part.delete() }
            if (!complete) { report(); return }
            if (!fits()) { folder.deleteRecursively(); fail(header.version, app.getString(R.string.update_unfit)); return }
            set(State(Stage.Waiting, header.version))
        } finally {
            receiving = false
        }
        prefs.edit().putBoolean("refused", false).commit()
        // Asked for on the phone: with this app on screen too, Android's question may come up.
        proceed(tapped = header.asked && visible)
    }

    /** It is this app, and newer. Android would refuse it too, but only after asking the user. */
    private fun fits(): Boolean {
        val manager = app.packageManager
        val next = manager.getPackageArchiveInfo(apk.path, 0) ?: return false
        return next.packageName == app.packageName && next.longVersionCode > manager.getPackageInfo(app.packageName, 0).longVersionCode
    }

    /** The user tapped on the update. */
    fun install() {
        if (!AVAILABLE) return
        if (!apk.isFile) {   // refused for good: a tap takes the message away
            set(State())
            notes().cancel(NOTE_ID)
            return
        }
        if (!mayInstall()) {
            prefs.edit().putLong("wantedAt", System.currentTimeMillis()).commit()
            val page = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${app.packageName}")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            if (runCatching { app.startActivity(page) }.isFailure) {
                Log.w(TAG, "This watch has no page to allow installing apps")
                set(_state.value.copy(stage = Stage.Blocked))
                scope.launch { report() }
            }
            return
        }
        scope.launch { proceed(tapped = true) }
    }

    /** Installs the app that is here, or notes what it waits for. True: tried again later. Blocks. */
    internal fun proceed(tapped: Boolean): Boolean {
        val version = _state.value.version
        if (!AVAILABLE || version.isEmpty() || !apk.isFile) return false
        val store = NoteStore.get(app).apply { refresh() }
        val unsent = store.pendingCount.value > 0
        val busy = Recording.state.value.recording || NoteSender.isSending || store.receiving.value != null || receiving
        val quiet = Build.VERSION.SDK_INT >= 31 && !prefs.getBoolean("refused", false)
        val step = synchronized(gate) {
            if (installing()) return false
            UpdateStep.next(busy || System.currentTimeMillis() - recordingAt in 0..START_MS, unsent, mayInstall(), quiet, visible, tapped)
                .also { if (it == UpdateStep.Install) installingAt = System.currentTimeMillis() }
        }
        when (step) {
            UpdateStep.Later -> {
                set(State(Stage.Waiting, version, unsent = unsent))
                UpdateInstallWorker.enqueue(app)
            }
            UpdateStep.Ask -> ask(version)
            UpdateStep.Install -> {
                set(State(Stage.Installing, version))
                try { commit(tapped) } catch (e: Exception) {
                    Log.w(TAG, "Installing the update failed: ${e.message}")
                    over()
                    fail(version, e.message.orEmpty())
                    return false
                }
            }
        }
        report()
        return step == UpdateStep.Later
    }

    private fun commit(tapped: Boolean) {
        abandon()
        val installer = app.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(app.packageName)
            setSize(apk.length())
            if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        }
        val id = installer.createSession(params)
        try {
            installer.openSession(id).use { session ->
                session.openWrite("jotter.apk", 0, apk.length()).use { out ->
                    apk.inputStream().use { it.copyTo(out) }
                    session.fsync(out)
                }
                // Android adds its answer to the intent, so it must be mutable; it only ever goes to our own receiver.
                val flags = PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
                val answer = Intent(app, UpdateReceiver::class.java).setAction(UpdateReceiver.ACTION_STATUS).putExtra(UpdateReceiver.TAPPED, tapped)
                session.commit(PendingIntent.getBroadcast(app, 0, answer, flags).intentSender)
            }
        } catch (e: Exception) {
            runCatching { installer.abandonSession(id) }
            throw e
        }
    }

    /**
     * A recording is about to start. False: Android is just installing the update and would cut it off. A question that is still
     * open is taken back, so that it cannot be answered while the recording runs.
     */
    fun makeWay(): Boolean {
        if (!AVAILABLE) return true
        synchronized(gate) {
            if (installing()) return false
            recordingAt = System.currentTimeMillis()
            if (!asking) return true
            asking = false
        }
        abandon()
        if (_state.value.stage == Stage.Installing) set(_state.value.copy(stage = Stage.Ask))
        return true
    }

    private fun installing() = System.currentTimeMillis() - installingAt in 0..INSTALL_MS

    private fun over() {
        synchronized(gate) { installingAt = 0; asking = false }
        Recording.updateOver(app)
    }

    private fun abandon() {
        val installer = app.packageManager.packageInstaller
        runCatching { installer.mySessions.forEach { s -> runCatching { installer.abandonSession(s.sessionId) } } }
    }

    /** Android wants a confirmation: right away when the user is waiting for it here, otherwise they are told. */
    internal fun confirm(tapped: Boolean, question: Intent?) {
        over()
        if (Build.VERSION.SDK_INT < 31) {   // Wear OS 3 has no such question, only a page that says it is not supported
            abandon()
            set(_state.value.copy(stage = Stage.Blocked))
            report()
            return
        }
        if (tapped && visible && question != null) {
            synchronized(gate) { asking = true }
            if (runCatching { app.startActivity(question.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }.isSuccess) return
            synchronized(gate) { asking = false }
        }
        abandon()
        prefs.edit().putBoolean("refused", true).commit()
        ask(_state.value.version)
        report()
    }

    /** The installation ended without an update; this version goes on. */
    internal fun ended(tapped: Boolean, status: Int, message: String?) {
        Log.w(TAG, "Android did not install the update: $status $message")
        over()
        val version = _state.value.version
        if (version.isEmpty()) return
        when (status) {
            // "Cancel" in Android's question, or a recording that took it back. Also the end of a try the watch does not allow.
            PackageInstaller.STATUS_FAILURE_ABORTED -> if (_state.value.stage != Stage.Blocked) { set(State(Stage.Ask, version)); report() }
            PackageInstaller.STATUS_FAILURE_BLOCKED -> { set(State(Stage.Blocked, version, message.orEmpty())); report() }
            PackageInstaller.STATUS_FAILURE_CONFLICT, PackageInstaller.STATUS_FAILURE_INCOMPATIBLE, PackageInstaller.STATUS_FAILURE_INVALID ->
                fail(version, app.getString(R.string.update_unfit))
            PackageInstaller.STATUS_FAILURE_STORAGE -> fail(version, app.getString(R.string.update_no_space))
            else -> if (tapped) fail(version, message ?: "Android $status") else {
                prefs.edit().putBoolean("refused", true).commit()   // once more, by the user
                ask(version)
                report()
            }
        }
    }

    private fun fail(version: String, why: String) {
        set(State(Stage.Failed, version, why))
        report()
    }

    private fun ask(version: String) {
        set(State(Stage.Ask, version))
        val open = PendingIntent.getActivity(
            app, NOTE_ID, Intent(app, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP).putExtra(MainActivity.EXTRA_UPDATE, true),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        notes().createNotificationChannel(NotificationChannel(CHANNEL, app.getString(R.string.channel_updates), NotificationManager.IMPORTANCE_DEFAULT))
        notes().notify(
            NOTE_ID,
            NotificationCompat.Builder(app, CHANNEL).setSmallIcon(R.drawable.ic_stat_feather)
                .setContentTitle(app.getString(R.string.update_ready, version)).setContentText(app.getString(R.string.update_tap))
                .setContentIntent(open).setAutoCancel(true).build(),
        )
    }

    private fun notes() = app.getSystemService(NotificationManager::class.java)

    /** This is the new version, started right after it was installed. */
    internal fun replaced() {
        folder.deleteRecursively()
        prefs.edit().clear().commit()
        _state.value = State()
        notes().cancel(NOTE_ID)
        report()
    }

    /** Tells the phone which version this is and how far an update is. Blocks. An older phone app does not listen. */
    internal fun report() {
        if (!AVAILABLE) return
        runCatching {
            val s = _state.value
            val payload = JSONObject().put("v", 1).put("version", BuildConfig.VERSION_NAME).put("stage", s.stage.id)
                .put("next", s.version).put("why", s.why).put("debug", BuildConfig.DEBUG).toString().toByteArray(Charsets.UTF_8)
            val nodes = Tasks.await(
                Wearable.getCapabilityClient(app).getCapability(Protocol.PHONE_CAPABILITY, CapabilityClient.FILTER_REACHABLE), 10, TimeUnit.SECONDS,
            ).nodes
            for (node in nodes) Tasks.await(Wearable.getMessageClient(app).sendMessage(node.id, Protocol.APP_PATH, payload), 10, TimeUnit.SECONDS)
        }.onFailure { Log.i(TAG, "The phone does not hear about the update: ${it.message}") }
    }

    companion object {
        private const val TAG = "JotterUpdate"
        private const val CHANNEL = "updates"
        private const val NOTE_ID = 3
        /** How long after a tap the way through the settings of the watch may take. */
        private const val WANTED_MS = 10 * 60 * 1000L
        /** An installation that Android has not ended the app for after this time does not hold up a recording any more. */
        private const val INSTALL_MS = 2 * 60 * 1000L
        /** So long an installation the user has confirmed takes at most. */
        private const val ANSWER_MS = 60_000L
        /** So long a recording takes at most to start. */
        private const val START_MS = 10_000L

        val AVAILABLE = BuildConfig.SELF_UPDATE

        @Volatile private var instance: WatchUpdate? = null
        fun get(context: Context): WatchUpdate = instance ?: synchronized(this) {
            instance ?: WatchUpdate(context.applicationContext).also { instance = it }
        }
    }
}

/** Installs an update that is on the watch once nothing speaks against it; looks again less and less often. */
class UpdateInstallWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val update = WatchUpdate.get(applicationContext)
        if (update.state.value.stage != WatchUpdate.Stage.Waiting) return Result.success()
        return if (update.proceed(tapped = false)) Result.retry() else Result.success()
    }

    companion object {
        fun enqueue(context: Context, policy: ExistingWorkPolicy = ExistingWorkPolicy.KEEP) {
            val request = OneTimeWorkRequestBuilder<UpdateInstallWorker>()
                .setInitialDelay(1, TimeUnit.MINUTES)   // not when the app is only left for a moment
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 10, TimeUnit.MINUTES)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork("update-install", policy, request)
        }
    }
}

/** Hears how an installation went, and in the new version that it was installed (declared in src/selfUpdate). */
class UpdateReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (!WatchUpdate.AVAILABLE) return
        val update = WatchUpdate.get(context)
        val tapped = intent.getBooleanExtra(TAPPED, false)
        val work: () -> Unit = when (intent.action) {
            Intent.ACTION_MY_PACKAGE_REPLACED -> update::replaced
            ACTION_STATUS -> when (val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
                PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                    val question = IntentCompat.getParcelableExtra(intent, Intent.EXTRA_INTENT, Intent::class.java);
                    { update.confirm(tapped, question) }
                }
                PackageInstaller.STATUS_SUCCESS -> return   // this process ends now; the new version hears of it above
                else -> {
                    val message = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE);
                    { update.ended(tapped, status, message) }
                }
            }
            else -> return
        }
        // The phone is told as part of it, which takes a moment and must not hold up the main thread.
        val pending = goAsync()
        CoroutineScope(Dispatchers.IO).launch { try { work() } finally { pending.finish() } }
    }

    companion object {
        const val ACTION_STATUS = "app.jotter.wear.UPDATE_STATUS"
        const val TAPPED = "tapped"
    }
}
