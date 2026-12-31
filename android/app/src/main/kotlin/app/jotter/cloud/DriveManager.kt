package app.jotter.cloud

import android.app.Application
import android.content.Intent
import android.content.IntentSender
import android.os.Build
import androidx.work.Constraints
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.OutOfQuotaPolicy
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.workDataOf
import app.jotter.core.DocsRule
import app.jotter.core.DriveApi
import app.jotter.core.DriveListingCache
import app.jotter.core.DriveRetry
import app.jotter.core.DriveSync
import app.jotter.core.DriveSyncReport
import app.jotter.core.LocalFile
import app.jotter.core.OldRecordings
import app.jotter.core.OldRule
import app.jotter.core.ReadMarks
import app.jotter.core.RemoteFile
import app.jotter.core.RecordedDate
import app.jotter.core.SyncEntry
import app.jotter.core.TranscriptDocs
import app.jotter.core.sync
import app.jotter.data.WatchReturn
import app.jotter.data.Stars
import app.jotter.data.TranscriptSources
import app.jotter.data.NoteStore
import app.jotter.data.OldCleaner
import app.jotter.data.SettingsStore
import app.jotter.data.SyncedAudio
import app.jotter.data.UnreadTracker
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

private class SignInNeeded : Exception()

data class DriveUiState(
    val signedIn: Boolean = false,
    val email: String = "",
    val syncing: Boolean = false,
    /** Epoch millis of the last finished sync run; 0 = never. */
    val lastSync: Long = 0,
    /** Last problem, already worded (English: provider errors are not translated); null when the last run was fine. */
    val error: String? = null,
    /** Google no longer grants access silently: the user has to sign in again (shown as a button, not as an error text). */
    val needsSignIn: Boolean = false,
    /** What Drive knows about the audio of the files, by file name: what was done to it (on any device) and its original's digest. */
    val audio: Map<String, SyncedAudio> = emptyMap(),
)

/**
 * Optional two-way sync of the audio folder (recordings and transcripts) with a "Jotter" folder in the user's Google Drive.
 * Scope drive.file: the app only sees the folder and the files created by this app or by the Windows app (same Google project).
 */
class DriveManager private constructor(private val app: Application) {
    private val store = DriveStore(app)
    private val lock = Mutex()
    /** The Drive folder as the last sync saw it: a look that finds nothing new on Drive does not read the folder again. */
    private val seen = DriveListingCache(log = { android.util.Log.i("Jotter", it) })

    /** When the last sync ended, whether it went through or not ([android.os.SystemClock.elapsedRealtime]); 0 = not since the app started. */
    @Volatile var lastRun = 0L
        private set
    private fun audio() = store.entries().values.filter { it.audioMark.isNotEmpty() }.associate { it.name to SyncedAudio(it.audioMark, it.audioOrigin, it.sha256) }
    private val _state = MutableStateFlow(DriveUiState(store.enabled, store.email, lastSync = store.lastSync, audio = audio()))
    val state: StateFlow<DriveUiState> = _state.asStateFlow()

    val enabled get() = store.enabled

    /** Epoch millis of the last sync that went through; 0 = never. */
    val lastSync get() = store.lastSync

    /**
     * The names of the files that are on Drive already. A recording among them that still waits for its transcript went up
     * unfinished (the cloud service was away then): another device may have finished it meanwhile.
     */
    fun known(): Set<String> = store.entries().values.mapTo(HashSet()) { it.name }

    private val _localChanges = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
    /** Emits when a run changed the audio folder (downloads, renames, removals): the note list has to be read again. */
    val localChanges: SharedFlow<Unit> = _localChanges.asSharedFlow()

    private val _settingsChanged = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
    /** Emits when a run took over "Delete old recordings" or the Google Docs option as another device set it: whoever shows the settings reads them again. */
    val settingsChanged: SharedFlow<Unit> = _settingsChanged.asSharedFlow()

    private val oldRuleCache = OldRule.Cache()
    /** The run that just ended removed old recordings: they still have to go to the Drive trash. */
    private var oldRemoved = false

    /**
     * "Delete old recordings", after a sync that went through (the stars are current then): first the setting itself, which
     * the devices share through a property of the Drive folder, then, once a day, the clean-up. True when recordings went.
     */
    private fun cleanOld(api: DriveApi, folder: String, noteStore: NoteStore, driveRead: Boolean, known: Collection<SyncEntry>): Boolean {
        val settings = SettingsStore(app)
        val local = settings.load().run { OldRule(deleteOld, deleteOldValue, deleteOldUnit, deleteOldAt) }
        val rule = oldRuleCache.check(api, folder, local, driveRead) ?: return false
        if (rule == local && (!rule.on || !OldCleaner.isDue(app))) return false
        var s = settings.load()
        // The user may have changed the rule while Drive was answering.
        if (OldRule(s.deleteOld, s.deleteOldValue, s.deleteOldUnit, s.deleteOldAt) != local) return false
        if (rule != local) {
            s = s.copy(deleteOld = rule.on, deleteOldValue = rule.value, deleteOldUnit = rule.unit, deleteOldAt = rule.at)
            settings.save(s)
            OldCleaner.dueNow(app)
            _settingsChanged.tryEmit(Unit)
        }
        if (!s.deleteOld) return false
        // Only what Drive has as it is here goes: a recording that could not go up yet stays until it has, so whatever this
        // removes is in the trash of Drive at least (on this phone it may be gone for good). No listing: nothing this time.
        val files = runCatching { noteStore.fileStamps() }.getOrNull() ?: return false
        val waiting = OldRecordings.notOnDrive(files, known)
        return runCatching { OldCleaner.run(app, noteStore, s, RecordedDate.byNote(known)) { it in waiting } }.getOrDefault(0) > 0
    }

    private val transcriptDocs = TranscriptDocs(log = { android.util.Log.i("Jotter", it) })

    /** "Save transcripts as Google Docs": the docs follow the transcripts this run found on Drive; the option itself is shared with the other devices. */
    private fun syncDocs(api: DriveApi, folder: String, listing: List<RemoteFile>) {
        val settings = SettingsStore(app)
        val s = settings.load()
        val rule = transcriptDocs.sync(api, folder, listing, DocsRule(s.driveDocs, s.driveDocsAt, s.driveDocsTrash))
        val latest = settings.load()
        if (rule.at <= latest.driveDocsAt) return   // also when the user changed it here meanwhile
        settings.save(latest.copy(driveDocs = rule.on, driveDocsAt = rule.at, driveDocsTrash = false))
        _settingsChanged.tryEmit(Unit)
    }

    init { if (store.enabled) schedule() }

    /** Starts the sign-in. Returns the consent screen to launch, or null when access was already granted and is now active. */
    suspend fun signIn(): IntentSender? = try {
        when (val r = GoogleAuthorizer.authorize(app)) {
            is AuthResult.Consent -> r.intentSender
            is AuthResult.Token -> { activate(r.accessToken); null }
        }
    } catch (e: Exception) { fail(e); null }

    /** The result of the consent screen. */
    suspend fun consentResult(data: Intent?) {
        try { activate(GoogleAuthorizer.tokenFrom(app, data)) } catch (e: Exception) { fail(e) }
    }

    /** Deleting the Google Docs was asked for with this account; another one keeps its docs. */
    private fun forgetDocsTrash() {
        val settings = SettingsStore(app)
        val s = settings.load()
        if (!s.driveDocsTrash) return
        settings.save(s.copy(driveDocsTrash = false))
        _settingsChanged.tryEmit(Unit)
    }

    private suspend fun activate(token: String) {
        val email = withContext(Dispatchers.IO) { DriveApi({ token }).accountEmail() }
        if (email != store.email) forgetDocsTrash()
        store.clear()
        seen.drop()
        store.enabled = true
        store.email = email
        _state.value = DriveUiState(signedIn = true, email = email)
        schedule()
    }

    /** Forgets the account here. Nothing on Drive is touched; the app's access can also be removed in the Google account settings. */
    fun signOut() {
        forgetDocsTrash()
        store.clear()
        seen.drop()
        unschedule()
        WorkManager.getInstance(app).cancelUniqueWork(WORK_NAME_RETRY)
        _state.value = DriveUiState()
    }

    /** Is every one of these files on Drive as it is now, as far as the last sync knows? Null while Drive is off. */
    fun isSynced(files: List<LocalFile>): Boolean? {
        if (!store.enabled) return null
        val entries = store.entries().values
        return files.all { f -> entries.any { it.name.equals(f.name, ignoreCase = true) && !it.localChanged(f) } }
    }

    /** The recording dates fixed on Drive as the last sync saw them, by note name in lower case; none while Drive is off. */
    fun recordedDates(): Map<String, java.time.LocalDateTime> = if (store.enabled) RecordedDate.byNote(store.entries().values) else emptyMap()

    /** Why the last sync could not settle the note of this file (see [DriveSync.problemOf]); null when it could, or while Drive is off. */
    fun problemOf(file: String): String? = if (store.enabled) DriveSync.problemOf(store.problems, file) else null

    private fun fail(e: Exception) {
        if (e is kotlinx.coroutines.CancellationException) throw e
        if (e is SignInNeeded) { _state.update { it.copy(syncing = false, error = null, needsSignIn = true) }; return }
        _state.update { it.copy(syncing = false, error = e.message ?: e.javaClass.simpleName) }
    }

    /**
     * Mirrors the audio folder with the Drive folder in both directions (see [DriveSync]). Safe to call often: runs one at a time.
     * Returns null when Drive is off or the run failed (the error is in [state]).
     * With [fresh] the Drive folder is read in any case (the user asked for the refresh), also when Drive reports no change.
     * A run that fails is made up for by [retryLater]; [retrying]: this is such a run.
     */
    suspend fun sync(store: NoteStore, toTrash: Boolean, keepOriginals: Boolean, fresh: Boolean = false, retrying: Boolean = false): DriveSyncReport? {
        if (!this.store.enabled) return null
        return lock.withLock {
            _state.update { it.copy(syncing = true, error = null) }
            try {
                if (fresh) seen.drop()
                var report = withContext(Dispatchers.IO) { run(store, toTrash, keepOriginals) }
                if (oldRemoved) {
                    // Old recordings went here: one more run brings that to Drive, the list and a watch follow.
                    oldRemoved = false
                    report = withContext(Dispatchers.IO) { run(store, toTrash, keepOriginals) }
                    _localChanges.tryEmit(Unit)
                    WatchReturn.request(app)
                }
                this.store.lastSync = System.currentTimeMillis()
                this.store.failures = 0
                val marks = withContext(Dispatchers.IO) { audio() }
                _state.update { it.copy(syncing = false, error = null, needsSignIn = false, lastSync = this.store.lastSync, audio = marks) }
                if (report.localChanged) _localChanges.tryEmit(Unit)
                if (report.notesChanged) WatchReturn.request(app)
                report
            } catch (e: Exception) {
                fail(e)
                if (e !is SignInNeeded) retryLater(retrying)
                null
            } finally {
                lastRun = android.os.SystemClock.elapsedRealtime()
                _state.update { it.copy(syncing = false) }   // also when cancelled: "syncing" must not stay on
            }
        }
    }

    private suspend fun run(noteStore: NoteStore, toTrash: Boolean, keepOriginals: Boolean): DriveSyncReport {
        val token = when (val r = GoogleAuthorizer.authorize(app)) {
            is AuthResult.Token -> r.accessToken
            is AuthResult.Consent -> throw SignInNeeded()
        }
        val api = DriveApi({ token })
        store.useFolder(noteStore.treeUri)
        val folderChanged = store.folderChanged
        val entries = store.entries()
        var folder = store.folderId
        // Nothing new on Drive since the last sync: that sync's listing is still right and Drive is not asked for it again.
        // The folder is there then, too: its removal would be a change.
        var look = if (folder.isEmpty()) null else seen.look(api, folder)
        if (look?.known == null && (folder.isEmpty() || !api.folderUsable(folder))) {
            // First run, or the folder was deleted on Drive: use a fresh one; everything here is uploaded again, nothing is removed.
            folder = api.findOrCreateFolder(DriveApi.FOLDER_NAME)
            store.folderId = folder
            entries.clear()
            store.saveEntries(entries)
            store.forgetOtherFolders()
            look = null
        }
        val problems = store.problems.toMutableMap()
        val (report, listed) = try {
            DriveSync(api, SafLocalFolder(app, noteStore, toTrash, keepOriginals), folder, entries, { store.saveEntries(entries) }, problems = problems, stars = Stars(app), folderChanged = folderChanged).runWithListing(look?.known)
        } finally { if (problems != store.problems) store.problems = problems }
        if (folderChanged) store.folderSettled()
        val listing = listed ?: api.list(folder)   // the sync changed files on Drive: ask once for both steps below
        // Notes opened here are marked on Drive; notes opened on another device lose their dot here.
        val unread = UnreadTracker(app)
        val dotsCleared = unread.applyRead(ReadMarks.sync(api, folder, unread.opened(), listing))
        TranscriptSources(app).sync(api, listing)
        TranscriptSources(app, titles = true).sync(api, listing, titles = true)
        val starsChanged = Stars(app).sync(api, listing)
        if (cleanOld(api, folder, noteStore, look?.known == null, entries.values)) oldRemoved = true
        syncDocs(api, folder, listing)
        if (look != null && api.writes == 0) seen.keep(folder, look, listing)   // what this sync changed on Drive is not in its listing
        if (starsChanged) WatchReturn.request(app)   // a star set on another device shows on the watch too
        return if (dotsCleared || starsChanged) report.copy(dotsCleared = true) else report
    }

    /**
     * Background run as often as the settings say (30 minutes unless changed; not at all with "Off"), only with a network
     * connection (Android may move it to save power). Call again when the setting changed.
     * UPDATE, not KEEP: a run that is scheduled with another period gets the new one, and the time of the next run is not
     * started over each time the app starts.
     */
    fun schedule() {
        val minutes = SettingsStore(app).load().drivePollBackground
        if (!store.enabled || minutes <= 0) { unschedule(); return }
        val request = PeriodicWorkRequestBuilder<DriveSyncWorker>(minutes.toLong(), TimeUnit.MINUTES)
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .build()
        WorkManager.getInstance(app).enqueueUniquePeriodicWork(WORK_NAME, ExistingPeriodicWorkPolicy.UPDATE, request)
    }

    /**
     * One sync by the background worker as soon as there is a network connection, also when the app is closed meanwhile. For a
     * change made right before the app left the screen. One that is already running may have missed the change: this one follows it.
     */
    fun syncInBackground() {
        if (!store.enabled) return
        val request = OneTimeWorkRequestBuilder<DriveSyncWorker>()
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .build()
        WorkManager.getInstance(app).enqueueUniqueWork(WORK_NAME_ONCE, ExistingWorkPolicy.APPEND_OR_REPLACE, request)
    }

    /**
     * A sync failed: another one follows in the background as soon as there is a network, whether or not the app is open then
     * (what was recorded meanwhile would otherwise wait for the next run by the clock). With a network the waits grow.
     */
    private fun retryLater(retrying: Boolean) {
        if (!store.enabled) return   // signed out meanwhile
        val online = Connectivity.isOnline(app)
        if (online) store.failures++
        val minutes = DriveRetry.waitMinutes(online, store.failures, retrying) ?: return
        val request = OneTimeWorkRequestBuilder<DriveSyncWorker>()
            .setInputData(workDataOf(DriveSyncWorker.OWED_SINCE to System.currentTimeMillis()))
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .apply {
                if (minutes > 0) setInitialDelay(minutes, TimeUnit.MINUTES)   // expedited work cannot be delayed
                // Expedited: not held back while the phone sleeps. Before Android 12 this would need a notification.
                else if (Build.VERSION.SDK_INT >= 31) setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST)
            }
            .build()
        // Replacing would cancel the retry that is running right now, so that one is followed instead.
        val policy = if (retrying) ExistingWorkPolicy.APPEND_OR_REPLACE else ExistingWorkPolicy.REPLACE
        WorkManager.getInstance(app).enqueueUniqueWork(WORK_NAME_RETRY, policy, request)
    }

    private fun unschedule() { WorkManager.getInstance(app).cancelUniqueWork(WORK_NAME) }

    companion object {
        private const val WORK_NAME = "drive-sync"
        private const val WORK_NAME_ONCE = "drive-sync-once"
        private const val WORK_NAME_RETRY = "drive-sync-retry"

        @Volatile private var instance: DriveManager? = null

        /** One manager for the app and the background worker, so runs never overlap. */
        fun get(app: Application): DriveManager = instance ?: synchronized(this) { instance ?: DriveManager(app).also { instance = it } }
    }
}
