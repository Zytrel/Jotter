package app.jotter.cloud

import android.app.Application
import android.content.Intent
import android.content.IntentSender
import androidx.documentfile.provider.DocumentFile
import app.jotter.core.DriveApi
import app.jotter.core.DriveSyncPlanner
import app.jotter.core.LocalFile
import app.jotter.core.SyncEntry
import app.jotter.core.SyncPlan
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

data class DriveUiState(
    val signedIn: Boolean = false,
    val email: String = "",
    val syncing: Boolean = false,
    /** Epoch millis of the last finished upload run; 0 = never. */
    val lastSync: Long = 0,
    /** Last problem, already worded (English: provider errors are not translated); null when the last run was fine. */
    val error: String? = null,
)

/**
 * Optional one-way upload of the audio folder (recordings and transcripts) to a "Jotter" folder in the user's Google Drive.
 * Scope drive.file: the app only touches the folder and files it created itself. Removals go to the Drive trash.
 */
class DriveManager(private val app: Application) {
    private val store = DriveStore(app)
    private val lock = Mutex()
    private val _state = MutableStateFlow(DriveUiState(store.enabled, store.email, lastSync = store.lastSync))
    val state: StateFlow<DriveUiState> = _state.asStateFlow()

    val enabled get() = store.enabled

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

    private suspend fun activate(token: String) {
        val email = withContext(Dispatchers.IO) { DriveApi({ token }).accountEmail() }
        store.clear()
        store.enabled = true
        store.email = email
        _state.value = DriveUiState(signedIn = true, email = email)
    }

    /** Forgets the account here. Nothing on Drive is touched; the app's access can also be removed in the Google account settings. */
    fun signOut() {
        store.clear()
        _state.value = DriveUiState()
    }

    fun clearError() = _state.update { it.copy(error = null) }

    private fun fail(e: Exception) {
        if (e is kotlinx.coroutines.CancellationException) throw e
        _state.update { it.copy(syncing = false, error = e.message ?: e.javaClass.simpleName) }
    }

    /** Uploads what changed in the audio folder. [files] is read when the run starts and gives the folder's recordings and transcripts. Safe to call often. */
    suspend fun sync(files: () -> List<DocumentFile>) {
        if (!store.enabled) return
        lock.withLock {
            _state.update { it.copy(syncing = true) }
            try {
                withContext(Dispatchers.IO) { upload(files()) }
                store.lastSync = System.currentTimeMillis()
                _state.update { it.copy(syncing = false, error = null, lastSync = store.lastSync) }
            } catch (e: Exception) { fail(e) }
        }
    }

    private suspend fun upload(files: List<DocumentFile>) {
        val token = when (val r = GoogleAuthorizer.authorize(app)) {
            is AuthResult.Token -> r.accessToken
            is AuthResult.Consent -> throw IllegalStateException("Google needs you to sign in again (Settings, Google Drive).")
        }
        val api = DriveApi({ token })
        val byName = files.mapNotNull { f -> f.name?.let { it to f } }.toMap()
        val local = byName.map { (name, f) -> LocalFile(name, f.length(), f.lastModified()) }
        val entries = store.entries()
        var folder = store.folderId
        if (folder.isNotEmpty() && DriveSyncPlanner.plan(local, entries).isEmpty) return
        if (folder.isEmpty() || !api.folderUsable(folder)) {
            // First run, or the folder was deleted on Drive: use a fresh one and upload everything again.
            folder = api.findOrCreateFolder(DriveApi.FOLDER_NAME)
            store.folderId = folder
            entries.clear()
            store.saveEntries(entries)
        }
        execute(api, folder, entries, DriveSyncPlanner.plan(local, entries), byName)
    }

    private fun execute(
        api: DriveApi, folder: String, entries: MutableMap<String, SyncEntry>,
        plan: SyncPlan, byName: Map<String, DocumentFile>,
    ) {
        // Saved after every file: an interrupted run continues where it stopped.
        for (f in plan.create) {
            val doc = byName.getValue(f.name)
            val id = api.create(folder, f.name, mimeOf(f.name)) { app.contentResolver.openInputStream(doc.uri) ?: error("Cannot read ${f.name}") }
            entries[f.name] = SyncEntry(id, f.size, f.modified); store.saveEntries(entries)
        }
        for ((f, old) in plan.update) {
            val doc = byName.getValue(f.name)
            api.updateContent(old.driveId, mimeOf(f.name)) { app.contentResolver.openInputStream(doc.uri) ?: error("Cannot read ${f.name}") }
            entries[f.name] = old.copy(size = f.size, modified = f.modified); store.saveEntries(entries)
        }
        for ((name, old) in plan.trash) {
            api.trash(old.driveId)
            entries.remove(name); store.saveEntries(entries)
        }
    }

    private fun mimeOf(name: String) = when (name.substringAfterLast('.', "").lowercase()) {
        "txt" -> "text/plain"
        "m4a", "aac", "3gp" -> "audio/mp4"
        "mp3" -> "audio/mpeg"
        "wav" -> "audio/wav"
        "ogg", "opus" -> "audio/ogg"
        "flac" -> "audio/flac"
        else -> "application/octet-stream"
    }
}
