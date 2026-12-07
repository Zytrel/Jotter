package app.jotter

import android.app.Application
import android.content.Intent
import android.media.MediaPlayer
import android.net.Uri
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.jotter.core.ApiProvider
import app.jotter.core.NoteNaming
import app.jotter.data.JotterSettings
import app.jotter.data.Note
import app.jotter.data.NoteStore
import app.jotter.data.Outcome
import app.jotter.data.Pipeline
import app.jotter.data.SecretStore
import app.jotter.data.SettingsStore
import app.jotter.data.UnreadTracker
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

data class NoteItem(val key: String, val title: String, val named: Boolean, val unread: Boolean, val hasTranscript: Boolean, val error: String?)

sealed interface Status {
    data object Idle : Status
    data class Working(val done: Int, val total: Int) : Status
}

data class UiState(
    val settings: JotterSettings = JotterSettings(),
    val hasKey: Boolean = false,
    val notes: List<NoteItem> = emptyList(),
    val selectedKey: String? = null,
    val transcript: String = "",
    val status: Status = Status.Idle,
    val playing: Boolean = false,
    /** A one-off message for a snackbar (already worded, English: provider errors are not translated). */
    val message: String? = null,
    val folderLost: Boolean = false,
) {
    val selected get() = notes.firstOrNull { it.key == selectedKey }
}

class MainViewModel(app: Application) : AndroidViewModel(app) {
    private val settingsStore = SettingsStore(app)
    private val secrets = SecretStore(app)
    private val unread = UnreadTracker(app)
    private val lock = Mutex()
    private var all: List<Note> = emptyList()
    private val errors = mutableMapOf<String, String>()
    private var job: Job? = null
    private var player: MediaPlayer? = null

    private val _state = MutableStateFlow(UiState())
    val state: StateFlow<UiState> = _state.asStateFlow()

    init {
        reloadSettings()
        refresh(process = true)
    }

    private fun reloadSettings() {
        val s = settingsStore.load()
        _state.update { it.copy(settings = s, hasKey = secrets.hasKey(s.provider)) }
    }

    private fun store(): NoteStore? {
        val s = _state.value.settings
        if (!s.folderSet) return null
        return NoteStore(getApplication(), s.folderUri).takeIf { it.available }
    }

    /** Lists the folder; with [process] also runs the cloud pipeline for notes that have no proper name yet. */
    fun refresh(process: Boolean = false) {
        if (job?.isActive == true) return
        job = viewModelScope.launch {
            lock.withLock {
                val s = _state.value.settings
                if (!s.folderSet) { publish(emptyList()); return@withLock }
                val store = withContext(Dispatchers.IO) { store() }
                if (store == null) {
                    _state.update { it.copy(folderLost = true, notes = emptyList()) }
                    return@withLock
                }
                _state.update { it.copy(folderLost = false) }
                withContext(Dispatchers.IO) { runCatching { app.jotter.data.WearInbox(getApplication()).flush(store) } }
                withContext(Dispatchers.IO) { all = store.list() }
                withContext(Dispatchers.IO) { unread.sync(s.folderUri, all.map { it.baseName }) }
                publish(all)
                if (process) runPipeline(store, all.filter { !it.named || it.transcript == null })
            }
        }
    }

    private suspend fun runPipeline(store: NoteStore, pending: List<Note>) {
        if (pending.isEmpty()) return
        val pipeline = Pipeline(_state.value.settings, secrets)
        pending.forEachIndexed { i, note ->
            _state.update { it.copy(status = Status.Working(i, pending.size)) }
            runOne(store, pipeline, note, allowDelete = !note.named, renameToTitle = !note.named)
        }
        _state.update { it.copy(status = Status.Idle) }
        withContext(Dispatchers.IO) { all = store.list() }
        withContext(Dispatchers.IO) { unread.sync(_state.value.settings.folderUri, all.map { it.baseName }) }
        publish(all)
    }

    private suspend fun runOne(store: NoteStore, pipeline: Pipeline, note: Note, allowDelete: Boolean, renameToTitle: Boolean = true) {
        try {
            val outcome = withContext(Dispatchers.IO) { pipeline.process(store, note, allowDelete, renameToTitle) }
            errors.remove(note.baseName)
            if (outcome is Outcome.Renamed && outcome.newBase != outcome.oldBase) {
                unread.rename(outcome.oldBase, outcome.newBase)
                if (_state.value.selectedKey == outcome.oldBase) _state.update { it.copy(selectedKey = outcome.newBase) }
            }
        } catch (e: kotlinx.coroutines.CancellationException) {
            throw e
        } catch (e: Exception) {
            errors[note.baseName] = e.message ?: e.javaClass.simpleName
        }
    }

    private fun publish(notes: List<Note>) {
        val items = notes.map {
            NoteItem(
                key = it.baseName,
                title = if (it.named) NoteNaming.titleOf(it.baseName) else it.baseName,
                named = it.named,
                unread = unread.isUnread(it.baseName),
                hasTranscript = it.transcript != null,
                error = errors[it.baseName],
            )
        }
        _state.update { it.copy(notes = items) }
    }

    fun select(key: String?) {
        stopPlayback()
        if (key == null) { _state.update { it.copy(selectedKey = null, transcript = "") }; return }
        unread.markRead(key)
        _state.update { it.copy(selectedKey = key, transcript = "") }
        publish(all)
        viewModelScope.launch {
            val note = all.firstOrNull { it.baseName == key } ?: return@launch
            val text = withContext(Dispatchers.IO) { store()?.readTranscript(note).orEmpty() }
            _state.update { if (it.selectedKey == key) it.copy(transcript = text) else it }
        }
    }

    fun saveTranscript(text: String) {
        val key = _state.value.selectedKey ?: return
        val note = all.firstOrNull { it.baseName == key } ?: return
        viewModelScope.launch(Dispatchers.IO) {
            runCatching { store()?.writeTranscript(note.baseName, note.transcript, text) }
                .onFailure { m -> _state.update { it.copy(message = "Could not save the transcript: ${m.message}") } }
        }
    }

    fun retranscribe() {
        val key = _state.value.selectedKey ?: return
        val note = all.firstOrNull { it.baseName == key } ?: return
        val store = store() ?: return
        if (job?.isActive == true) return
        job = viewModelScope.launch {
            lock.withLock {
                _state.update { it.copy(status = Status.Working(0, 1)) }
                runOne(store, Pipeline(_state.value.settings, secrets), note, allowDelete = false)
                _state.update { it.copy(status = Status.Idle) }
                withContext(Dispatchers.IO) { all = store.list() }
                publish(all)
                _state.value.selectedKey?.let { select(it) }
            }
        }
    }

    fun rename(newTitle: String) {
        val key = _state.value.selectedKey ?: return
        val note = all.firstOrNull { it.baseName == key } ?: return
        val store = store() ?: return
        viewModelScope.launch {
            val ok = withContext(Dispatchers.IO) {
                val others = store.existingBaseNames().filter { it != note.baseName }
                val newBase = NoteNaming.renamedFor(note.baseName, newTitle, others, store.fallbackTime(note))
                (newBase == note.baseName || store.rename(note, newBase)).also { if (it) unread.rename(note.baseName, newBase) }
            }
            if (!ok) _state.update { it.copy(message = "The storage provider refused to rename the file.") }
            withContext(Dispatchers.IO) { all = store.list() }
            publish(all)
            // The old key is gone after a rename: select the note with the same recording time and new title.
            val sameTime = all.firstOrNull { NoteNaming.titleOf(it.baseName) == NoteNaming.sanitizeTitle(newTitle) }
            select(sameTime?.baseName)
        }
    }

    fun delete() {
        val key = _state.value.selectedKey ?: return
        val note = all.firstOrNull { it.baseName == key } ?: return
        val store = store() ?: return
        stopPlayback()
        viewModelScope.launch {
            withContext(Dispatchers.IO) { store.delete(note) }
            select(null)
            withContext(Dispatchers.IO) { all = store.list(); unread.sync(_state.value.settings.folderUri, all.map { it.baseName }) }
            publish(all)
        }
    }

    fun togglePlayback() {
        if (player != null) { stopPlayback(); return }
        val note = all.firstOrNull { it.baseName == _state.value.selectedKey } ?: return
        runCatching {
            player = MediaPlayer().apply {
                setDataSource(getApplication(), note.audio.uri)
                setOnCompletionListener { stopPlayback() }
                prepare()
                start()
            }
            _state.update { it.copy(playing = true) }
        }.onFailure {
            stopPlayback()
            _state.update { s -> s.copy(message = "Cannot play this file: ${it.message}") }
        }
    }

    private fun stopPlayback() {
        player?.runCatching { stop(); release() }
        player = null
        _state.update { it.copy(playing = false) }
    }

    // --- settings ---

    fun chooseFolder(uri: Uri) {
        val flags = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION
        getApplication<Application>().contentResolver.takePersistableUriPermission(uri, flags)
        updateSettings { it.copy(folderUri = uri.toString()) }
        refresh(process = true)
    }

    fun updateSettings(change: (JotterSettings) -> JotterSettings) {
        val next = change(_state.value.settings)
        settingsStore.save(next)
        _state.update { it.copy(settings = next, hasKey = secrets.hasKey(next.provider)) }
    }

    fun saveKey(provider: ApiProvider, key: String) {
        secrets.setKey(provider, key)
        _state.update { it.copy(hasKey = secrets.hasKey(it.settings.provider)) }
    }

    fun consumeMessage() = _state.update { it.copy(message = null) }

    override fun onCleared() {
        stopPlayback()
    }
}
