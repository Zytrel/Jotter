package app.jotter

import android.app.Application
import android.content.Intent
import android.content.IntentSender
import android.net.Uri
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.jotter.audio.AudioPlayer
import app.jotter.share.ShareKind
import app.jotter.audio.Recorder
import app.jotter.cloud.Connectivity
import app.jotter.cloud.DriveManager
import app.jotter.core.SpeechRoute
import app.jotter.core.AudioWork
import app.jotter.core.ApiClient
import app.jotter.core.ApiException
import app.jotter.core.ApiProvider
import app.jotter.core.AppLook
import app.jotter.core.ModelCatalog
import app.jotter.core.CloudFailure
import app.jotter.core.NoteNaming
import app.jotter.core.OldRecordings
import app.jotter.core.OutageWatch
import app.jotter.core.OwedTitle
import app.jotter.core.PeakStore
import app.jotter.core.RunScope
import app.jotter.data.TranscriptSources
import app.jotter.data.WatchEraser
import app.jotter.data.WatchLookSender
import app.jotter.data.WatchReturn
import app.jotter.data.WearProcessWorker
import app.jotter.data.AudioAction
import app.jotter.data.AudioEditor
import app.jotter.data.AudioEdits
import app.jotter.data.AudioInfoCache
import app.jotter.data.NoteAudio
import app.jotter.data.JotterSettings
import app.jotter.data.ListCache
import app.jotter.data.MissingKeyException
import app.jotter.data.MissingModelException
import app.jotter.speech.DraftTranscript
import app.jotter.speech.LocalSpeech
import app.jotter.speech.ModelDownloadWorker
import app.jotter.speech.ModelState
import app.jotter.data.Note
import app.jotter.data.NoteStore
import app.jotter.data.Stars
import app.jotter.data.Outcome
import app.jotter.data.Pipeline
import app.jotter.data.SecretStore
import app.jotter.data.SettingsStore
import app.jotter.data.OwedEdits
import app.jotter.data.OwedTitles
import app.jotter.data.SilentNotes
import app.jotter.data.TrashItem
import app.jotter.data.endpoint
import app.jotter.data.UnreadTracker
import app.jotter.update.AppUpdater
import app.jotter.widget.WidgetNotes
import app.jotter.widget.Widgets
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.time.ZoneId

/** How far a recording got through the cloud pipeline (transcription and title). */
enum class CloudState { Done, Pending, Error }

data class NoteItem(val key: String, val title: String, val named: Boolean, val unread: Boolean, val error: String?,
    val fileName: String,
    /** Recording time from the name, otherwise the file's modification time; epoch millis. */
    val recordedAt: Long,
    /** Duration and size are null until read from the file. */
    val durationMs: Long?,
    val size: Long?,
    val cloud: CloudState,
    /** Starred notes cannot be deleted. */
    val starred: Boolean = false,
    /** How the transcript begins; empty until it is read. */
    val preview: String = "",
    /** Its title is a plain one because the service that writes titles gave none. */
    val owedTitle: OwedTitle? = null,
) {
    /** It gets no title from the service before the user changes something: the key, the credit or the model. */
    val titleProblem get() = owedTitle != null && owedTitle.why != OwedTitle.Why.Away

    /** The Google account behind the Gemini key is empty: explained in plain words instead of [error]. */
    val noGeminiCredit get() = error != null && CloudFailure.noGeminiCredit(error)
}

/** What a tap on a home screen widget wants from the app. */
sealed interface Launch {
    /** Show this note (its key). */
    data class Open(val key: String) : Launch
    /** Start a recording; the app asks for the microphone first when it has to. */
    data object Record : Launch
    /** Choose audio files to add. */
    data object AddAudio : Launch
}

/** What the provider said about the stored API key the last time it was asked. */
enum class KeyState { Unchecked, Valid, Rejected }

sealed interface Status {
    data object Idle : Status
    data class Working(val done: Int, val total: Int) : Status
}

/** The setting the user asked for and what it would remove right now. */
data class OldAsk(val on: Boolean, val value: Int, val unit: String, val count: Int, val starred: Int)

data class UiState(
    val settings: JotterSettings = JotterSettings(),
    /** The providers with a stored key. */
    val keys: Set<ApiProvider> = emptySet(),
    /** What the providers said about their keys; no entry = not asked, or no answer. */
    val keyStates: Map<ApiProvider, KeyState> = emptyMap(),
    /** Every model a key may use, as its provider listed them; no entry until asked or when the list could not be read. */
    val models: Map<ApiProvider, List<String>> = emptyMap(),
    val notes: List<NoteItem> = emptyList(),
    /** The folder [notes] was read from; differs from the chosen one until that has been read. */
    val listedFolder: String = "",
    /** The Drive sync changed the folder and it has not been read again yet. */
    val listStale: Boolean = false,
    /** When the folder was last changed (epoch millis); 0 = not since the app started. */
    val folderSince: Long = 0,
    val selectedKey: String? = null,
    val transcript: String = "",
    /** What the speech model on the phone has written so far of the open note, while it is at it; never edited or saved. */
    val heard: String = "",
    /** Counts the notes that were opened: stays the same while the open one gets another name. */
    val opened: Int = 0,
    /** The open note was closed because its recording is gone. */
    val gone: Boolean = false,
    val status: Status = Status.Idle,
    /** A one-off message for a snackbar (already worded, English: provider errors are not translated). */
    val message: String? = null,
    val folderLost: Boolean = false,
    /** The folder could not be read the last time: [notes] is what was known before. */
    val folderFailed: Boolean = false,
    /** Recordings are being moved into the app's storage. */
    val moving: Boolean = false,
    /** Contents of the "Recently deleted" folder, read when that screen opens; null until it has been read. */
    val trash: List<TrashItem>? = null,
    /** The "Recently deleted" folder could not be read: [trash] is null then. */
    val trashFailed: Boolean = false,
    /** The open note's audio state (null while it is measured, or when it cannot be edited). */
    val audio: NoteAudio? = null,
    /** An audio action (or Restore) runs on the open note. */
    val audioBusy: Boolean = false,
    /** "Delete old recordings" was switched on or its period shortened: the question before that counts. */
    val oldAsk: OldAsk? = null,
    /** The speech model for transcription on the phone. */
    val speech: ModelState = ModelState(),
    /** The recording that is being transcribed right now. */
    val processingKey: String? = null,
    /** Deleted a moment ago and still to be brought back: what the "Undo" message is about. */
    val pendingDelete: String? = null,
    /** Not listed: recordings on their way out. */
    val hidden: Set<String> = emptySet(),
) {
    val selected get() = notes.firstOrNull { it.key == selectedKey }

    /** Whether the chosen folder has been read: only then does an empty [notes] mean that it holds no recordings. */
    val listed get() = listedFolder == settings.folderUri

    /** The key of the provider that transcribes: without it nothing is processed. */
    val hasKey get() = settings.provider in keys
    val keyState get() = keyStates[settings.provider] ?: KeyState.Unchecked

    /**
     * Whether the cloud service can transcribe what is meant for it: it has a key the provider did not reject (an own server
     * needs an address instead).
     */
    val cloudReady get() = settings.cloud.cloudSpeech && keyState != KeyState.Rejected &&
        (hasKey || (settings.provider == ApiProvider.CUSTOM && settings.customUrl.isNotBlank()))

    /** Whether recordings can be transcribed, on the phone or by the cloud service: all, or with "long recordings only" at least some. */
    val canTranscribe get() = cloudReady || (settings.cloud.phoneSpeech && speech.installed)

    /** Whether this one can. Everything about the transcription of a note is only offered while this holds. */
    fun canTranscribe(note: NoteItem?) = if (note == null) canTranscribe else settings.cloud.route(note.durationMs, cloudReady, speech.installed) != SpeechRoute.Wait
}

/** How long a deleted recording can be brought back with "Undo". */
private const val UNDO_MS = 4000L

class MainViewModel(app: Application) : AndroidViewModel(app) {
    /** Transcript beginnings by recording, each with the state of the file it was read from. */
    private val previews = mutableMapOf<String, Pair<String, String>>()

    private val settingsStore = SettingsStore(app)
    private val secrets = SecretStore(app)
    private val unread = UnreadTracker(app)
    private val stars = Stars(app)
    /** Shared with the watch-recording worker: only one of them processes notes at a time (see [WearProcessWorker.processLock]). */
    private val lock = WearProcessWorker.processLock
    private var all: List<Note> = emptyList()
    /** The folder [all] was read from. */
    private var allFolder = ""
    /** Listings in start order. A newer result (also a failure) wins over a late one. */
    private var reads = 0
    private var lastResult = 0
    /**
     * False from the start of the app until its folder has been read: the list on screen is then the one kept from the last
     * time ([ListCache]) and [all] is still empty, so nothing can be done with a recording yet.
     */
    private var listRead = false
    /** A note that was opened from the kept list: it gets its transcript and its player as soon as the folder has been read. */
    private var openOwed: String? = null
    /** [Note.transcriptStamp] of the text the open note shows; null while it is being read. */
    private var shownStamp: String? = null
    private val errors = mutableMapOf<String, String>()
    private var job: Job? = null
    private var rerun = false
    private var rerunList = false
    /** A refresh wants the Drive sync at its end. Kept while a processing run waits for its turn: the sync follows that one. */
    private var syncOwed = false
    /** A Drive sync waits for its turn: it takes along every change made until it starts. */
    private var syncWaiting = false
    /** The wait for more changes of the same kind before a sync (see [driveSync]). */
    private var settleJob: Job? = null
    private var infoJob: Job? = null
    private val cloudJobs = HashMap<ApiProvider, Job>()
    private val info = AudioInfoCache(app)
    val drive = DriveManager.get(app)
    val updater = AppUpdater.get(app)
    private var lastPurge = 0L
    private var lastPrune = 0L
    /** Not in the cache folder: Android empties that when storage runs low, and every waveform would be measured again. */
    private val peaks = PeakStore(java.io.File(app.noBackupFilesDir, "peaks").also { dir ->
        val before = java.io.File(app.cacheDir, "peaks")   // where earlier versions kept them
        if (before.exists() && (dir.exists() || !before.renameTo(dir))) before.deleteRecursively()
    })
    val player = AudioPlayer(app, viewModelScope, takeFocus = { _state.value.settings.pauseOthersPlaying }, peakStore = peaks, find = { key -> note(key)?.audio?.uri }) { message -> _state.update { it.copy(message = text(R.string.error_play, message)) } }

    private val _state = MutableStateFlow(UiState())
    val state: StateFlow<UiState> = _state.asStateFlow()

    /** Whether the phone is online; drives the cloud icon in the list's top bar. */
    val online: StateFlow<Boolean> = Connectivity.online(app)
        .stateIn(viewModelScope, SharingStarted.Eagerly, Connectivity.isOnline(app))

    init {
        // Known before the first answer: a model that is simply there must not count as one that has just arrived.
        _state.update { it.copy(speech = ModelState(installed = LocalSpeech.installed(getApplication()))) }
        viewModelScope.launch {
            ModelDownloadWorker.state(getApplication()).collect { speech ->
                val before = _state.value.speech.installed
                _state.update { it.copy(speech = speech) }
                // The model has just arrived: what waited for it is transcribed now.
                if (speech.installed && !before && _state.value.settings.cloud.phoneSpeech) refresh(process = true)
            }
        }
    }

    private val _refreshing = MutableStateFlow(false)
    /** True while a refresh started from the list (refresh button or pull) is scanning and syncing. */
    val refreshing: StateFlow<Boolean> = _refreshing.asStateFlow()

    /** What a tap on a home screen widget asked for; the UI carries it out and clears it. */
    val launch = MutableStateFlow<Launch?>(null)

    init {
        WearProcessWorker.viewModels++
        reloadSettings()
        WatchLookSender.send(getApplication())   // a watch app that is new, or a phone app that is newer than its look there
        showKeptList()
        checkCloud()
        refresh(process = true)
        // A recording from the watch was stored: list and process it.
        viewModelScope.launch { WearProcessWorker.received.collect { titlesFailed = false; arrived() } }
        // "Full sync" on the watch: a recording deleted there was deleted here too.
        viewModelScope.launch {
            WatchEraser.erased.collect { key ->
                if (_state.value.selectedKey == key) closeGone()
                else if (player.state.value.key == key) player.release()
                refresh(process = false)
            }
        }
        // The transcript of the open note while it is being made, here or by the background worker.
        viewModelScope.launch {
            DraftTranscript.now.collect { draft ->
                if (draft != null) _state.update { if (it.selectedKey == draft.note) it.copy(heard = draft.text) else it }
            }
        }
        // A recording is finished while others may still wait for their turn: its title and transcript show now.
        viewModelScope.launch {
            DraftTranscript.over.collect {
                look()
                if (_state.value.heard.isNotEmpty()) _state.value.selectedKey?.let { loadTranscript(it) }
            }
        }
        // A recording that plays with the app in the background is not cut off by an update.
        viewModelScope.launch { player.state.map { it.playing }.distinctUntilChanged().collect { updater.hold(AppUpdater.PLAYING, it) } }
        // A recording made on the phone was saved: list and process it.
        viewModelScope.launch { Recorder.saved.drop(1).collect { arrived() } }
        // The Drive sync changed the folder (download, rename, removal): read it again.
        // Only the list: what the sync brought needs no second sync right behind it.
        // Another device changed "Delete old recordings" or the Google Docs option: the settings on screen follow.
        viewModelScope.launch {
            drive.settingsChanged.collect {
                val stored = settingsStore.load()
                _state.update { it.copy(settings = it.settings.withShared(stored)) }
            }
        }
        viewModelScope.launch { drive.localChanges.collect { _state.update { it.copy(listStale = true) }; refresh(process = false, sync = false) } }
        // Back online after a failed Drive run: try again right away, so the cloud icon does not stay red until the next change.
        viewModelScope.launch { online.drop(1).collect { if (it && drive.enabled && drive.state.value.error != null) driveSync() } }
        // Another device changed what it did to the open recording (same audio, new state): show it.
        viewModelScope.launch {
            drive.state.map { it.audio }.distinctUntilChanged().drop(1).collect {
                val key = _state.value.selectedKey
                if (key != null && !_state.value.audioBusy) analyzeAudio(key)
            }
        }
    }

    private fun text(id: Int, vararg args: Any?): String = getApplication<Application>().getString(id, *args)

    private fun reloadSettings() {
        val s = settingsStore.load()
        _state.update { it.copy(settings = s, keys = savedKeys()) }
    }

    private fun savedKeys() = ApiProvider.entries.filter { secrets.hasKey(it) }.toSet()

    /**
     * The list as it was when the folder was last read, on screen with the first picture; the folder is read right behind it
     * and what changed meanwhile then shows without the list being built anew. Nothing is shown for another folder than the
     * chosen one, and an empty list is not trusted: the app then waits for the folder as it always did.
     */
    private fun showKeptList() {
        val s = _state.value.settings
        if (!s.folderSet) return
        val kept = ListCache.read(getApplication(), s.folderUri)
        if (kept.isNullOrEmpty()) return
        val zone = ZoneId.systemDefault()
        val owed = owedTitles()
        val items = kept.map { item(it.baseName, it.extension, it.modifiedAt, it.hasTranscript, it.durationMs, it.size, zone, owed) }
        _state.update { it.copy(notes = items, listedFolder = s.folderUri) }
    }

    /** The titles a service still owes in the chosen folder, for the rows of one list ([item]); null with titles from the cloud switched off. */
    private fun owedTitles() = _state.value.settings.takeIf { it.cloud.titles }?.let { OwedTitles(getApplication(), it.folderUri) }

    /** A recording as the list shows it. The same for the kept list and for the folder: what did not change stays as it is on screen. */
    private fun item(
        baseName: String, extension: String, modifiedAt: Long, hasTranscript: Boolean, durationMs: Long?, size: Long?, zone: ZoneId, owed: OwedTitles?,
    ): NoteItem {
        val named = NoteNaming.isAlreadyNamed(baseName)
        val error = errors[baseName]
        return NoteItem(
            key = baseName,
            title = if (named) NoteNaming.titleOf(baseName) else baseName,
            named = named,
            unread = unread.isUnread(baseName),
            error = error,
            fileName = "$baseName.$extension",
            recordedAt = NoteNaming.recordedAt(baseName)?.atZone(zone)?.toInstant()?.toEpochMilli() ?: modifiedAt,
            durationMs = durationMs,
            size = size,
            cloud = when {
                error != null -> CloudState.Error
                named && hasTranscript -> CloudState.Done
                else -> CloudState.Pending
            },
            starred = stars.isStarred(baseName),
            preview = previews[baseName]?.second.orEmpty(),
            owedTitle = if (hasTranscript) owed?.get("$baseName.$extension")?.takeUnless { it.givenUp } else null,
        )
    }

    private fun store(): NoteStore? {
        val s = _state.value.settings
        if (!s.folderSet) return null
        return NoteStore(getApplication(), s.folderUri).takeIf { it.available }
    }

    /** Lists the folder; with [process] also runs the cloud pipeline for notes that have no proper name yet. Ends with a Drive sync. */
    fun refresh(process: Boolean = false) = refresh(process, sync = true)

    /**
     * [sync] false leaves out the Drive sync at the end when the run changed nothing: for the list after a sync, and around a
     * sync that the caller runs itself. Every sync asks Google for the whole folder, so one per occasion is enough.
     */
    private fun refresh(process: Boolean, sync: Boolean) {
        if (job?.isActive == true) {
            if (process) rerun = true else rerunList = true
            if (sync) syncOwed = true
            return
        }
        job = viewModelScope.launch {
            var worked = false
            var arrived = false
            var looked = false
            // Something else is processing (a recording from the watch in the background): the kept list would stay without its
            // files until that is done. Read the folder once without waiting; the run below reads it again when its turn comes.
            if (!listRead && lock.isLocked) look()
            lock.withLock {
                val s = _state.value.settings
                if (!s.folderSet) { all = emptyList(); allFolder = s.folderUri; listRead = true; publish(emptyList()); return@withLock }
                val store = withContext(Dispatchers.IO) { store() }
                if (store == null) {
                    all = emptyList()
                    allFolder = ""
                    listRead = true
                    ListCache.clear(getApplication())
                    _state.update { it.copy(folderLost = true, notes = emptyList(), listedFolder = "") }
                    if (openOwed != null) select(null)
                    return@withLock
                }
                _state.update { it.copy(folderLost = false) }
                // A recording that only now reaches the folder has to go to Drive, also when this refresh was asked to leave the sync out.
                // Off screen with nothing to process here, the background worker takes it there behind its transcript (see [arrived]):
                // a sync from here would send it up as it was recorded first, and a minimized app may have no network for it.
                if (withContext(Dispatchers.IO) { runCatching { app.jotter.data.WearInbox(getApplication()).takeIn(store) } }.getOrDefault(false)) {
                    if (process || AppScreen.visible) arrived = true else WearProcessWorker.takeOver(getApplication())
                }
                if (!readNotes(store)) return@withLock   // nothing is processed or cleaned up by an old list; the screen says it
                // Another folder was chosen meanwhile: [all] is not what this store holds, so nothing may be done with it here.
                if (allFolder != store.treeUri) { if (process) rerun = true else rerunList = true; return@withLock }
                syncUnread()
                publish(all)
                // The clean-ups come after the list: they touch only the trash and the backup folders, and at the start of the
                // app the list should not wait for them.
                if (s.trash && System.currentTimeMillis() - lastPurge > PURGE_EVERY_MS) {
                    lastPurge = System.currentTimeMillis()
                    withContext(Dispatchers.IO) { runCatching { store.purgeTrash(s.trashDays, keep = stars::isStarred) } }
                }
                // Like the trash: at most once an hour, not on every refresh (three folder listings each time, slow through the
                // storage framework, and a refresh follows every Drive change).
                if (s.backupPrune && System.currentTimeMillis() - lastPrune > PURGE_EVERY_MS) {
                    lastPrune = System.currentTimeMillis()
                    withContext(Dispatchers.IO) { runCatching { store.pruneBackups(s.backupPruneValue, s.backupPruneUnit, keep = copiesToKeep(store)) } }
                }
                // With "Delete old recordings" on, what the clean-up takes next is not edited or transcribed first: it is left
                // as it is, and the clean-up is asked for (right below, or with Drive after the next sync).
                val old = if (process) app.jotter.data.OldCleaner.leaves(getApplication(), s, all, drive::recordedDates) else emptySet()
                // "Delete old recordings" without Drive: once a day, right after the setting changed and for what was just left.
                // With Drive the sync does it, after it went through (see DriveManager.cleanOld).
                if (s.deleteOld && !drive.enabled && app.jotter.data.OldCleaner.isDue(getApplication())) {
                    val removed = withContext(Dispatchers.IO) { runCatching { app.jotter.data.OldCleaner.run(getApplication(), store, s, drive.recordedDates()) }.getOrDefault(0) }
                    if (removed > 0) {
                        if (!readNotes(store)) return@withLock
                        syncUnread()
                        publish(all)
                        watchSync()   // the copies a watch kept go too
                    }
                }
                // A recording that something else wrote a moment ago may still be growing: it waits, for the processing and
                // for the cloud alike (a note that got its title first would never be processed, and half a file is no note).
                val waiting = if (process) store.stillWritten(all) else emptySet()
                val leave = waiting + old
                // A recording that is stored while this run is busy shows in the list at once (see [look]), but belongs to the next
                // run: here it would get its title without its audio having been processed.
                val scope = RunScope(all.map { it.baseName })
                // A recording that went to Drive unfinished (its transcription or its audio edits had to wait) may have been finished
                // by another device meanwhile: look there first, so that nothing is done twice or left with two names.
                suspend fun lookAtDrive(open: List<Note>): Boolean {
                    if (looked || !drive.enabled || open.isEmpty()) return true
                    val known = withContext(Dispatchers.IO) { drive.known() }
                    if (open.none { it.fileName in known }) return true
                    drive.sync(store, s.trash, s.keepsOriginalsInDrive)
                    looked = true
                    if (!readNotes(store)) return false
                    publish(all)
                    return true
                }
                unedited = emptySet()
                if (process && allFolder == store.treeUri) {
                    if (AppScreen.visible && !lookAtDrive(toEdit(store, leave))) return@withLock
                    if (allFolder == store.treeUri && autoProcess(store, leave)) worked = true
                }
                val pipeline = pipeline()
                val asked = titleSettings
                cloudAway = null
                // Transcribed before, but the service could not write the title then. Not those of this run: it has just asked for them.
                val untitled = if (!process || titlesFailed || _state.value.folderFailed || allFolder != store.treeUri) emptyList()
                    else withContext(Dispatchers.IO) { pipeline.owedTitles(store, leave) }
                if (process && !_state.value.folderFailed && allFolder == store.treeUri && _state.value.canTranscribe) {
                    store.silent.keepOnly(all)
                    fun pending() = if (allFolder != store.treeUri) emptyList() else all.filter { (!it.named || it.transcript == null) && it.baseName !in leave && scope.covers(it.baseName, it.named) && !knownSilent(it, store.silent) }
                    // Only for those whose turn it is now: for one that waits (for the speech model, say) this sync would send the new
                    // ones up as they were recorded.
                    val next = pending().let { all -> withContext(Dispatchers.IO) { all.filter { pipeline.canRun(it, cloudOnly = it.baseName in unedited) } } }
                    if (!lookAtDrive(next)) return@withLock
                    if (runPipeline(store, pipeline, pending())) worked = true
                }
                if (untitled.isNotEmpty() && !Connectivity.isOnline(getApplication())) cloudAway = CloudFailure.Offline
                else if (untitled.isNotEmpty()) {
                    if (!lookAtDrive(untitled)) return@withLock
                    if (allFolder == store.treeUri && giveTitles(store, pipeline, untitled)) worked = true
                }
                // Brought by a look at Drive, or stored by another app while this run was busy.
                if (process && allFolder == store.treeUri && all.any { !scope.covers(it.baseName, it.named) }) rerun = true
                if (pipeline.titles.failure != null) { if (asked == titleSettings) titlesFailed = true }
                else if (pipeline.titles.answered) {
                    if (titlesFailed) rerun = true   // the service writes titles again: the others get theirs too
                    titlesFailed = false
                }
                pipeline.titles.failure?.takeIf { it.passes && cloudAway == null }?.let { cloudAway = it }
                cloudAway?.let { WearProcessWorker.retryLater(getApplication(), it) }   // the service is only away for the moment
                if (waiting.isNotEmpty()) processLater()
            }
            // Not after a refresh that only read the list (the start of the app, a pull on the list).
            if (worked) watchSync()
            // One sync for this run and for the refreshes asked for meanwhile. With a processing run waiting (a new recording came
            // in), the sync follows that run: the recording goes up once, finished, not first as it was recorded.
            if ((sync && !looked) || worked || arrived) syncOwed = true   // synced a moment ago: again only for what changed since
            if (syncOwed && !rerun) { syncOwed = false; driveSync() }
            runPendingRefresh()
        }
    }

    /** A recording was stored: list and process it. Off screen it is only listed, the background worker does the rest ([WearProcessWorker]). */
    private fun arrived() {
        showArrived()
        if (AppScreen.visible) refresh(process = true) else refresh(process = false, sync = false)
    }

    /**
     * A recording was just stored in the folder. When a Drive sync or a processing run is busy, the refresh that takes care of
     * the recording waits for it, which can take a while: the list shows the recording right away all the same.
     */
    private fun showArrived() {
        if (lock.isLocked || job?.isActive == true) viewModelScope.launch { look() }
    }

    /**
     * Shows the folder as it is right now, without waiting for what is processing or syncing. Only reads: nothing is processed,
     * cleaned up or synced. Does nothing when the folder cannot be read; the refresh that follows says so.
     */
    private suspend fun look() {
        val s = _state.value.settings
        if (!s.folderSet) return
        val store = withContext(Dispatchers.IO) { store() } ?: return
        val started = ++reads
        val notes = withContext(Dispatchers.IO) { runCatching { store.list() }.getOrNull() } ?: return
        // The length of the new recording first, so that its row appears complete. With many new ones the list comes first.
        val fresh = notes.filter { info.cached(it) == null }
        if (fresh.size <= 3) withContext(Dispatchers.IO) { fresh.forEach { runCatching { info.read(it) } } }
        if (store.treeUri != _state.value.settings.folderUri || !take(store, notes, started)) return
        // Only adds: a run may be renaming a recording at this moment, and its old name must not be forgotten before that is noted.
        withContext(Dispatchers.IO) { unread.arrived(store.treeUri, notes.map { it.baseName }) }
        publish(all)
    }

    /**
     * The folder has been read: the open note goes on under the name its files have now, or closes when they are gone. [before]:
     * the names listed until then. A rename is never taken for a deletion (see [NoteStore.trail]).
     */
    private fun followOpen(before: List<String>) {
        val key = _state.value.selectedKey ?: return
        val now = NoteStore.trail.find(key, before, all.map { it.baseName }, allFolder)
        if (now == null) {
            if (all.isNotEmpty()) { closeGone(); return }
            // An empty list can also be a folder that cannot be read right now: asked again in a way that says so.
            viewModelScope.launch {
                val empty = withContext(Dispatchers.IO) { runCatching { store()!!.fileStamps() }.isSuccess }
                if (empty && all.isEmpty() && _state.value.selectedKey == key) closeGone()
            }
            return
        }
        if (now != key) {
            app.jotter.data.OldCleaner.openNote = now
            if (openOwed == key) openOwed = now
            _state.update { it.copy(selectedKey = now) }
            player.renamed(key, now, if (NoteNaming.isAlreadyNamed(now)) NoteNaming.titleOf(now) else now)
            if (_state.value.audio == null) analyzeAudio(now)   // measured under the old name, the answer would be dropped
        }
        if (openOwed != null) {
            // Opened from the kept list: it gets its transcript and its player now.
            openOwed = null
            select(now)
        } else {
            val stamp = all.firstOrNull { it.baseName == now }?.transcriptStamp
            if (stamp != shownStamp) viewModelScope.launch { loadTranscript(now) }
        }
    }

    /** The recording of the open note is gone (deleted on another device, or it held no speech): back to the list. */
    private fun closeGone(message: Int = R.string.open_note_gone) {
        if (player.state.value.key == _state.value.selectedKey) player.release()
        select(null)
        _state.update { it.copy(gone = true, message = text(message)) }
    }

    /**
     * Which backups and replaced versions the clean-up leaves: those named like a starred note (copies of one name get " (2)"
     * and so on), and the originals of starred recordings, which keep the name they had before their title.
     */
    private fun copiesToKeep(store: NoteStore): (String) -> Boolean {
        val editor = AudioEditor(getApplication(), store)
        val originals = store.list().filter { stars.isStarred(it.baseName) }
            .mapNotNull { editor.originalFileOf(it.fileName)?.name }.toSet()
        return { file ->
            val name = file.substringBeforeLast('.')
            file in originals || stars.isStarred(name) || stars.isStarred(name.replace(Regex(""" \(\d+\)$"""), ""))
        }
    }

    private var laterJob: Job? = null

    /** Processes again once the recordings that were still being written have settled. */
    private fun processLater() {
        laterJob?.cancel()
        laterJob = viewModelScope.launch {
            kotlinx.coroutines.delay(SETTLE_MS + 500)
            refresh(process = true)
        }
    }

    /** Runs the refresh that was asked for while another job was busy. */
    private fun runPendingRefresh() {
        if (!rerun && !rerunList) return
        val process = rerun
        rerun = false
        rerunList = false
        job = null
        refresh(process, sync = false)   // the sync they wanted has just started, or is still owed and follows this run
    }

    /** The recordings whose audio the Processing settings still have to look at: new ones, and those that got their transcript first. */
    private suspend fun toEdit(store: NoteStore, waiting: Set<String>): List<Note> {
        if (!_state.value.settings.editsAudio) return emptyList()
        val editor = AudioEditor(getApplication(), store)
        return withContext(Dispatchers.IO) {
            all.filter { AudioEditor.editable(it) && it.baseName !in waiting && it.baseName !in editFailed && (it in store.owed || (!it.named && !editor.seen(it))) }
        }
    }

    /** Recordings whose edit failed since the app came on screen: they are tried again the next time it does, not with every refresh. */
    private val editFailed = java.util.concurrent.ConcurrentHashMap.newKeySet<String>()

    /** An edit by the Processing settings failed: the recording stays as it is, and one that is owed its edit ([OwedEdits]) gets a few more tries. */
    private fun editFailure(store: NoteStore, note: Note, why: Throwable) {
        android.util.Log.w("Jotter", "Processing ${note.fileName} failed: ${why.message}")
        editFailed += note.baseName
        store.owed.failed(note)
    }

    /** New recordings that [autoProcess] did not get to because the app is off screen: the phone does not transcribe them before. */
    private var unedited = emptySet<String>()

    /**
     * De-click, normalize and trim new recordings as the Processing settings say, before they are transcribed. Begins only while
     * the app is on screen, like the transcription on the phone: the one it is at when the app is left is finished (see
     * [handOver]), the others follow when the app is opened. The cloud service does not wait for that: what it transcribed
     * meanwhile is edited then and keeps its transcript (see [OwedEdits]).
     * Each content is looked at once; a failure leaves the recording as it is.
     */
    private suspend fun autoProcess(store: NoteStore, waiting: Set<String>): Boolean {
        val s = _state.value.settings
        if (!s.editsAudio) { withContext(Dispatchers.IO) { store.owed.keepOnly(emptyList()) }; return false }
        if (all.isNotEmpty()) withContext(Dispatchers.IO) { store.owed.keepOnly(all) }
        val pending = toEdit(store, waiting)
        if (pending.isEmpty()) return false
        val editor = AudioEditor(getApplication(), store)
        var changed = false
        for ((i, note) in pending.withIndex()) {
            if (!AppScreen.visible) {
                unedited = pending.drop(i).mapTo(HashSet()) { it.baseName }
                break
            }
            _state.update { it.copy(status = Status.Working(i, pending.size), processingKey = note.baseName) }
            val done = withContext(Dispatchers.IO) {
                runCatching { editor.autoProcess(note, s, drive.state.value.audio[note.fileName]) }
                    .onSuccess { store.owed.remove(note) }
                    .onFailure { editFailure(store, note, it) }.getOrDefault(false)
            }
            if (done) {
                changed = true
                // In the player right now: it gets the new sound at once, not after all the others were processed.
                if (player.state.value.key == note.baseName && readNotes(store)) followPlayer()
            }
        }
        _state.update { it.copy(status = Status.Idle, processingKey = null) }
        if (changed && readNotes(store)) publish(all)
        return changed
    }

    /**
     * The service found no speech in this recording before and it has not changed since ([SilentNotes]): it is not sent again
     * by itself, and the list says why, as it did right after that try.
     */
    private fun knownSilent(note: Note, silent: SilentNotes): Boolean {
        if (note !in silent) return false
        errors.getOrPut(note.baseName) { text(R.string.pipeline_no_speech, note.fileName) }
        return true
    }

    /** A service that is only away for the moment, from this run: recordings or titles wait for it. */
    private var cloudAway: CloudFailure? = null

    /**
     * The service could not write a title since the app came on screen: those it owes are asked for again at the next opening, after
     * a change of the settings or by the retry, not with every refresh.
     */
    private var titlesFailed = false

    /** Counts the changes of what the titles are made with: a run that began before one says nothing about the service now. */
    private var titleSettings = 0
    private var titlesJob: Job? = null

    /** The service, its model or its access changed: every title it owes is asked for again, also those it had refused too often. */
    private fun titlesAnew() {
        titleSettings++
        titlesFailed = false
        OwedTitles(getApplication(), _state.value.settings.folderUri).changeAll { asNew() }
    }

    /** Asks an own server for the titles it owes once its fields rest: whether it has a model list ([checkProvider]) does not matter. */
    private fun titlesOnceTyped() {
        titlesJob?.cancel()
        titlesJob = viewModelScope.launch {
            kotlinx.coroutines.delay(TYPING_MS)
            refresh(process = true, sync = false)
        }
    }

    /** The titles the service still owes ([Pipeline.owedTitles]). False when no recording got one. */
    private suspend fun giveTitles(store: NoteStore, pipeline: Pipeline, untitled: List<Note>): Boolean {
        var given = false
        for (note in untitled) {
            if (pipeline.titles.stopped) break
            val named = withContext(Dispatchers.IO) {
                runCatching { pipeline.giveTitle(store, note) }.onFailure { android.util.Log.w("Jotter", "Naming ${note.fileName} failed: ${it.message}") }.getOrNull()
            } ?: continue
            if (named.oldBase != named.newBase) {
                unread.rename(named.oldBase, named.newBase)
                renamedWhilePending(named.oldBase, named.newBase)
            }
            WearProcessWorker.cloudWorks(getApplication())
            given = true
        }
        // Also without a new title: why one is missing may have changed.
        if (given) {
            if (readNotes(store)) publish(all)
        } else if (allFolder == store.treeUri) publishItems(all)
        return given
    }

    /** False when there was nothing to transcribe or name. */
    private suspend fun runPipeline(store: NoteStore, pipeline: Pipeline, listed: List<Note>): Boolean {
        if (listed.isEmpty()) return false
        // Meant for a service without a key, or for a speech model that is not there: those wait.
        // Those for the speech model on the phone wait off screen, for the refresh when the app is opened (MainActivity.onStart).
        val pending = withContext(Dispatchers.IO) { listed.filter { pipeline.canRun(it, cloudOnly = it.baseName in unedited) } }
        if (pending.isEmpty()) return false
        var away = false   // the service cannot be reached: what goes there waits for the retry
        val outage = OutageWatch()
        LocalSpeech.keepLoaded {
            for ((i, note) in pending.withIndex()) {
                // Asked again for each one: when the app has left the screen meanwhile, the one on the phone that was begun is finished
                // (see [handOver]), but no other is started.
                if (withContext(Dispatchers.IO) { !pipeline.canRun(note, cloudOnly = note.baseName in unedited, away = away) }) continue
                _state.update { it.copy(status = Status.Working(i, pending.size)) }
                val why = runOne(store, pipeline, note, allowDelete = !note.named, renameToTitle = !note.named)
                if (why?.passes == true) cloudAway = why
                if (!pipeline.onPhone && outage.endsRun(why)) away = true
            }
        }
        _state.update { it.copy(status = Status.Idle) }
        if (readNotes(store)) {
            syncUnread()
            publish(all)
        }
        return true
    }

    private fun pipeline() = _state.value.let { Pipeline(getApplication(), it.settings, secrets, it.cloudReady) }

    /** Returns why the cloud service could not be used, or null. */
    private suspend fun runOne(store: NoteStore, pipeline: Pipeline, note: Note, allowDelete: Boolean, renameToTitle: Boolean = true, asked: Boolean = false): CloudFailure? {
        // Renamed while it waited for its turn, or while it is transcribed (see [rename]): what is shown belongs to the name it has.
        _state.update { it.copy(processingKey = NoteStore.trail.find(note.baseName, emptyList(), all.map { n -> n.baseName }, store.treeUri) ?: note.baseName) }
        fun key() = _state.value.processingKey ?: note.baseName
        try {
            val outcome = withContext(Dispatchers.IO) {
                pipeline.process(store, note, allowDelete, renameToTitle, asked, cloudOnly = note.baseName in unedited)
            }
            if (outcome == Outcome.Deferred) return null
            errors.remove(key())
            if (pipeline.serviceWorked(outcome)) WearProcessWorker.cloudWorks(getApplication())
            if (outcome is Outcome.Renamed && outcome.newBase != outcome.oldBase) {
                unread.rename(outcome.oldBase, outcome.newBase)
                renamedWhilePending(outcome.oldBase, outcome.newBase)
            }
            if (outcome is Outcome.Changed) {
                if (asked) _state.update { it.copy(message = text(R.string.retranscribe_changed)) }
                else if (outcome.open) processLater()
            }
            // A new name is followed as soon as the list has it (see followOpen), so that the note is never without its title.
            if (outcome is Outcome.DeletedNoSpeech && _state.value.selectedKey == key()) closeGone(R.string.open_note_silent)
        } catch (e: kotlinx.coroutines.CancellationException) {
            throw e
        } catch (e: MissingModelException) {
            errors.remove(key())
        } catch (e: MissingKeyException) {
            // Not an error to shout about: the list just shows "Not processed yet"; the hint lives in Settings and the detail view.
            errors.remove(key())
        } catch (e: Exception) {
            errors[key()] = e.message ?: e.javaClass.simpleName
            // Nothing that failed on the phone itself gets better with a connection.
            return if (pipeline.onPhone) null else CloudFailure.of(e)
        } finally {
            _state.update { it.copy(processingKey = null) }
            DraftTranscript.end()
        }
        return null
    }

    /** Notes which recordings are new. Never the names of one folder for another: all of that one's would lose or get their dots. */
    private suspend fun syncUnread() {
        val folder = allFolder
        if (folder.isEmpty() || folder != _state.value.settings.folderUri) return
        val names = all.map { it.baseName }
        withContext(Dispatchers.IO) { unread.sync(folder, names) }
    }

    /** False when the folder could not be read: the list then stays as it was, and [UiState.folderFailed] says so. */
    private suspend fun readNotes(store: NoteStore): Boolean {
        val started = ++reads
        val notes = withContext(Dispatchers.IO) {
            runCatching { store.list() }.onFailure { android.util.Log.w("Jotter", "Reading the folder failed: ${it.message}") }.getOrNull()
        }
        if (store.treeUri != _state.value.settings.folderUri) return false
        if (started < lastResult) return allFolder == store.treeUri && !_state.value.folderFailed
        if (notes == null) {
            lastResult = started
            _state.update { it.copy(folderFailed = true) }
            return false
        }
        if (!take(store, notes, started)) return false
        // What was remembered about recordings that are gone goes with them, or these stores only ever grow.
        // A folder that cannot be read did not get here (see [NoteStore.list]): an empty list means that there are none.
        withContext(Dispatchers.IO) {
            info.keepOnly(notes)
            peaks.keepOnly(notes.mapNotNull { it.audioVersion })
            AudioEdits(getApplication()).keepOnly(notes)
        }
        return true
    }

    /**
     * [notes] is the folder now, unless a listing that began later is already shown: a slower, older one would make a recording
     * that has just appeared vanish again for a moment.
     */
    private fun take(store: NoteStore, notes: List<Note>, started: Int): Boolean {
        if (store.treeUri != _state.value.settings.folderUri || started < lastResult) return false
        lastResult = started
        if (_state.value.folderFailed) _state.update { it.copy(folderFailed = false) }
        if (allFolder != store.treeUri) previews.clear()
        if (previews.isNotEmpty()) {
            val stamps = notes.associate { it.baseName to it.transcriptStamp }
            previews.entries.removeAll { (name, preview) -> stamps[name] != preview.first }
        }
        all = notes
        allFolder = store.treeUri
        listRead = true
        return true
    }

    /**
     * The player goes on with the recording as it is in the folder now. Processing and the Drive sync write it anew under the
     * same name, and a player that has it open would go on in a file that no longer is what it was, also when the note is
     * closed and opened again.
     */
    private fun followPlayer() {
        val note = player.state.value.key?.let(::note) ?: return
        val stamp = note.audioRevision
        if (player.stamp != stamp) player.replaced(note.audio.uri, stamp)
    }

    /**
     * The names the open note was last looked for in (see [followOpen]); null before the first time and after a change of the
     * folder. Not the names on screen: [publishItems] alone can already show the new name of a note that is still open under its old one.
     */
    private var followed: List<String>? = null

    private fun publish(notes: List<Note>) {
        val before = followed ?: _state.value.notes.map { it.key }
        publishItems(notes)
        followed = notes.map { it.baseName }
        followOpen(before)
        followPlayer()   // after the names: the player knows the recording by its new one then
        // The open note's file changed (processed, downloaded from Drive): measure it again for its status line.
        _state.value.selectedKey?.let { key ->
            val note = notes.firstOrNull { it.baseName == key }
            if (note != null && note.audioRevision != analyzedStamp && !_state.value.audioBusy) analyzeAudio(key)
        }
        // Duration and size are slow to read through the storage framework: fill them in afterwards.
        infoJob?.cancel()
        infoJob = viewModelScope.launch {
            notes.filter { info.cached(it) == null }.chunked(10).forEach { chunk ->
                withContext(Dispatchers.IO) { chunk.forEach { info.read(it) } }
                publishItems(notes)
            }
            // Only the modern look shows how the transcripts begin.
            if (_state.value.settings.look != AppLook.MODERN) return@launch
            val missing = notes.filter { it.transcript != null && it.baseName !in previews }
            if (missing.isEmpty()) return@launch
            val store = withContext(Dispatchers.IO) { store() } ?: return@launch
            missing.chunked(20).forEach { chunk ->
                val read = withContext(Dispatchers.IO) {
                    chunk.mapNotNull { note ->
                        runCatching { store.preview(note) }.getOrNull()?.let { note.baseName to (note.transcriptStamp to it) }
                    }.toMap()
                }
                if (notes !== all || store.treeUri != allFolder) return@launch
                previews.putAll(read)
                // Previews belong only to the list. Do not rebuild metadata or republish the widgets and disk cache.
                _state.update { state -> state.copy(notes = state.notes.map { row ->
                    read[row.key]?.let { row.copy(preview = it.second) } ?: row
                }) }
            }
        }
    }

    private fun publishItems(notes: List<Note>) {
        if (!listRead) {
            // Still the list kept from the last start: only what this app itself changes can differ, the dots and the stars.
            _state.update { state -> state.copy(notes = state.notes.map { it.copy(unread = unread.isUnread(it.key), starred = stars.isStarred(it.key)) }) }
            return
        }
        val zone = ZoneId.systemDefault()
        val owed = owedTitles()
        val items = notes.map {
            val details = info.cached(it)
            item(it.baseName, it.extension, it.modifiedAt, it.transcript != null, details?.durationMs, details?.size, zone, owed)
        }
        // What was read from a folder that is no longer the chosen one is not shown.
        _state.update {
            if (allFolder != it.settings.folderUri) it.copy(notes = emptyList(), listedFolder = "")
            else it.copy(notes = items, listedFolder = allFolder, listStale = false)
        }
        // The list widgets on the home screen show the same list (written only when something they show changed).
        if (allFolder == _state.value.settings.folderUri) {
            WidgetNotes.publish(getApplication(), notes)
            // And the next start of the app shows it with its first picture.
            if (_state.value.settings.folderSet) ListCache.publish(getApplication(), allFolder, notes)
        }
    }

    /** Opening a note clears its dot, here and (when it had one) soon on the other devices. */
    private fun markRead(key: String) {
        if (unread.markRead(key)) driveSync(settle = READ_SETTLE_MS)
    }

    /** Puts a note into the player; with [start] it plays right away and counts as read. */
    fun play(key: String, start: Boolean = true) {
        val note = note(key) ?: return
        if (start) {
            markRead(key)
            publishItems(all)
        }
        player.load(key, if (note.named) NoteNaming.titleOf(key) else key, note.audio.uri, start, note.audioRevision)
    }

    /** Opens a note in the player without starting it; opening counts as reading it. */
    fun load(key: String) {
        markRead(key)
        publishItems(all)
        play(key, start = false)
    }

    /** The files of a listed note; null when it is gone. */
    fun note(key: String): Note? = all.firstOrNull { it.baseName == key }

    /**
     * What goes to another app; null when the note is gone. The text is the transcript exactly as [transcript] shows it (marks of
     * unclear words included). Google Keep and mail apps take the subject as the title; apps without one only get the text. With
     * both, the receiving app decides whether it takes both, and only apps that accept audio are offered.
     */
    fun sendIntent(key: String, kind: ShareKind, title: String, transcript: String): Intent? {
        val note = note(key) ?: return null
        val send = Intent(Intent.ACTION_SEND)
        if (kind == ShareKind.Audio) {
            send.putExtra(Intent.EXTRA_TITLE, note.fileName)
        } else {
            send.putExtra(Intent.EXTRA_TITLE, title).putExtra(Intent.EXTRA_SUBJECT, title).putExtra(Intent.EXTRA_TEXT, transcript)
        }
        if (kind == ShareKind.Text) return send.setType("text/plain")
        val mime = when (note.extension) {
            "m4a", "mp4", "aac" -> "audio/mp4"
            "mp3" -> "audio/mpeg"
            "wav" -> "audio/wav"
            "ogg", "opus" -> "audio/ogg"
            "flac" -> "audio/flac"
            else -> "audio/*"
        }
        send.setType(mime).putExtra(Intent.EXTRA_STREAM, note.audio.uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        send.clipData = android.content.ClipData.newRawUri(note.fileName, note.audio.uri)
        return send
    }

    /** Android hands over about 1 MB at most; the transcript of a recording of several hours can be more. */
    fun showShareTooLong() = _state.update { it.copy(message = text(R.string.share_too_long)) }

    fun select(key: String?) {
        app.jotter.data.OldCleaner.openNote = key
        analysisJob?.cancel()
        if (key == null) { openOwed = null; _state.update { it.copy(selectedKey = null, transcript = "", heard = "", audio = null) }; return }
        markRead(key)
        // Opened from the list kept from the last start: its files are known once the folder has been read (see followOpen).
        openOwed = key.takeIf { !listRead }
        shownStamp = null
        // Opened again (after a run): what is on screen stays until the new text is there.
        _state.update {
            if (it.selectedKey == key) it.copy(gone = false)
            else it.copy(selectedKey = key, transcript = "", heard = DraftTranscript.of(key), audio = null, opened = it.opened + 1, gone = false)
        }
        analyzeAudio(key)
        publishItems(all)
        if (player.state.value.key != key) play(key, start = false) else followPlayer()
        viewModelScope.launch { loadTranscript(key) }
    }

    /** Reads the transcript of the open note from its file. */
    private suspend fun loadTranscript(key: String) = saveLock.withLock {   // not while a save is writing it
        val note = note(key) ?: return@withLock
        // The file may be gone by now (renamed or removed by the Drive sync or the background run a moment ago, before the
        // list was read again): opening it throws then, and nothing would catch that here.
        val text = if (note.transcript == null) "" else withContext(Dispatchers.IO) { runCatching { store()?.readTranscriptOrNull(note) }.getOrNull() }
        if (_state.value.selectedKey != key) return@withLock
        shownStamp = note.transcriptStamp.takeIf { text != null }   // could not be read: the next listing tries again
        _state.update { it.copy(transcript = text.orEmpty(), heard = DraftTranscript.of(key)) }
    }

    private var analysisJob: Job? = null
    private var analyzedStamp: AudioWork.Revision? = null

    /** Measures the open note's audio for the status line (thumps, loudness, silence); runs in the background. */
    private fun analyzeAudio(key: String) {
        analysisJob?.cancel()
        val note = note(key) ?: return
        analyzedStamp = note.audioRevision
        if (!AudioEditor.editable(note)) { _state.update { it.copy(audio = null) }; return }
        val store = store() ?: return
        val declick = _state.value.settings.declickAudio
        val mark = drive.state.value.audio[note.fileName]
        // Measured before: shown with the note itself, so its lines do not change a moment after it opened.
        // Not when another recording has the same size and time: then only the file says which one was measured.
        if (_state.value.audio == null && all.none { it.baseName != key && it.audioVersion == note.audioVersion }) {
            val known = runCatching { AudioEditor(getApplication(), store).known(note, declick, mark) }.getOrNull()
            if (known != null) _state.update { if (it.selectedKey == key) it.copy(audio = known) else it }
        }
        analysisJob = viewModelScope.launch {
            val job = coroutineContext[Job]
            val audio = withContext(Dispatchers.IO) {
                runCatching { AudioEditor(getApplication(), store).analyze(note, declick, mark) { job?.isActive == false } }
                    .onFailure { android.util.Log.w("Jotter", "Measuring ${note.fileName} failed: ${it.message}") }
                    .getOrNull()
            }
            _state.update { if (it.selectedKey == key) it.copy(audio = audio) else it }
        }
    }

    /**
     * Runs an audio action on the open note, as offered in its status line. With the Backup setting off the original is only
     * kept when [keepOriginal] (the user agreed to it), so Restore can still bring it back.
     */
    fun editAudio(action: AudioAction?, keepOriginal: Boolean = false) = audioJob { store, note, audio, editor ->
        val s = _state.value.settings
        val mark = drive.state.value.audio[note.fileName]
        if (action == null) editor.restore(note, audio.digest, mark)
        else editor.edit(note, action, s.declickAudio, s.backupOriginals || keepOriginal, mark, audio.digest)
    }

    /** Whether running [action] on the open note replaces it without keeping the original (Backup setting off, nothing kept yet). */
    fun editLosesOriginal(): Boolean {
        val audio = _state.value.audio ?: return false
        return !_state.value.settings.backupOriginals && audio.edit?.original == null && (audio.edit == null || audio.edit.pristine)
    }

    private fun audioJob(block: (NoteStore, Note, NoteAudio, AudioEditor) -> Unit) {
        val key = _state.value.selectedKey ?: return
        val audio = _state.value.audio ?: return
        val note = note(key) ?: return
        val store = store() ?: return
        if (_state.value.audioBusy) return
        _state.update { it.copy(audioBusy = true) }
        viewModelScope.launch {
            lock.withLock {
                // The player lets go of the file while it is rewritten; it is loaded again below.
                player.release()
                val failure = withContext(Dispatchers.IO) { runCatching { block(store, note, audio, AudioEditor(getApplication(), store)) }.exceptionOrNull() }
                if (failure != null) _state.update { it.copy(message = text(R.string.error_edit_audio, failure.message)) }
                readNotes(store)
                publish(all)
                _state.update { it.copy(audioBusy = false) }
                if (_state.value.selectedKey == key) {
                    play(key, start = false)
                    analyzeAudio(key)
                }
            }
            watchSync()
            driveSync()
        }
    }

    fun saveTranscript(text: String) {
        val key = _state.value.selectedKey ?: return
        val folder = allFolder
        viewModelScope.launch {
            saveLock.withLock {
                // Looked up inside the lock: a second save must see the transcript file the first one created, otherwise the
                // storage provider creates "<name> (1).txt" next to it.
                if (folder != allFolder || folder != _state.value.settings.folderUri) return@withLock
                val note = note(key) ?: return@withLock
                val result = withContext(Dispatchers.IO) {
                    runCatching {
                        val files = store()?.takeIf { it.treeUri == folder } ?: return@runCatching null
                        synchronized(NoteStore.NAMING) {
                            // The edit belongs to the note, whatever happened to its name or its audio since the list was read.
                            val current = files.current(note) ?: error("Recording removed")
                            val name = current.baseName
                            val before = files.transcriptBytes(current.transcript)
                            check(current.transcript == null || before != null) { "Cannot read transcript" }
                            files.writeTranscript(name, current.transcript, text).also {
                                if (before != null) {
                                    app.jotter.data.Timings.move(getApplication(), String(before, Charsets.UTF_8), text)
                                    TranscriptSources(getApplication()).move(
                                        TranscriptSources.key(name, before), TranscriptSources.key(name, text.toByteArray(Charsets.UTF_8)))
                                }
                            }
                        }
                    }
                }
                result.onSuccess { file ->
                    if (file == null || allFolder != folder || folder != _state.value.settings.folderUri) return@onSuccess
                    all = all.map { if (it.baseName == key) it.copy(transcript = file) else it }
                    previews[key] = note.transcriptStamp to app.jotter.core.TranscriptPreview.read(text.reader())
                    publish(all)
                    // The saved text is the shown transcript now (the Save button compares against it).
                    _state.update { if (it.selectedKey == key) it.copy(transcript = text) else it }
                    watchSync()
                    driveSync()
                }.onFailure { m -> _state.update { it.copy(message = text(R.string.error_save_transcript, m.message)) } }
            }
        }
    }
    private val saveLock = Mutex()

    fun retranscribe() {
        if (_state.value.let { !it.canTranscribe(it.selected) }) return
        val key = _state.value.selectedKey ?: return
        val note = note(key) ?: return
        val store = store() ?: return
        if (job?.isActive == true) return
        job = viewModelScope.launch {
            lock.withLock {
                _state.update { it.copy(status = Status.Working(0, 1), processingKey = key) }
                val s = _state.value.settings
                // What the Processing settings ask for and this recording has not had yet comes first, as for a new recording.
                var current = note
                if (s.editsAudio && AudioEditor.editable(note)) {
                    player.release()   // the player lets go of the file while it is rewritten; it is loaded again below
                    val changed = withContext(Dispatchers.IO) {
                        runCatching { AudioEditor(getApplication(), store).autoProcess(note, s, drive.state.value.audio[note.fileName], again = note !in store.owed) }
                            .onSuccess { store.owed.remove(note) }
                            .onFailure { editFailure(store, note, it) }.getOrDefault(false)
                    }
                    if (changed) {
                        readNotes(store)
                        current = all.firstOrNull { it.baseName == key } ?: note
                    }
                }
                val pipeline = pipeline()
                runOne(store, pipeline, current, allowDelete = false, asked = true)
                pipeline.titles.failure?.takeIf { it.passes }?.let { WearProcessWorker.retryLater(getApplication(), it) }   // its title follows
                _state.update { it.copy(status = Status.Idle) }
                readNotes(store)
                publish(all)
                _state.value.selectedKey?.let { select(it) }
            }
            watchSync()
            driveSync()
            runPendingRefresh()
        }
    }

    fun rename(key: String, newTitle: String) {
        val note = note(key) ?: return
        val store = store() ?: return
        viewModelScope.launch {
            var newBase = note.baseName
            val ok = withContext(Dispatchers.IO) {
                synchronized(NoteStore.NAMING) {
                    // Its transcription may have ended a moment ago: then it has a transcript now, and maybe a title.
                    val others = mutableSetOf<String>()
                    val notes = runCatching { store.list(others) }.getOrNull() ?: return@withContext false
                    val now = store.current(note, notes = notes) ?: return@withContext false
                    others.remove(now.baseName.lowercase())
                    newBase = NoteNaming.renamedFor(now.baseName, newTitle, others, store.fallbackTime(now))
                    if (newBase == now.baseName) return@withContext true
                    if (!runCatching { store.rename(now, newBase) }.getOrDefault(false)) return@withContext false
                    unread.rename(now.baseName, newBase)
                    stars.move(now.baseName, newBase)
                    true
                }
            }
            if (ok) {
                // It is being transcribed right now: the list and the open note go on showing that.
                DraftTranscript.renamed(key, newBase)
                _state.update { if (it.processingKey == key) it.copy(processingKey = newBase) else it }
            }
            if (!ok) _state.update { it.copy(message = text(R.string.error_rename_refused)) }
            readNotes(store)
            publish(all)
            if (ok) player.renamed(key, newBase, NoteNaming.titleOf(newBase))   // the open note was followed already
            if (ok && newBase != note.baseName) watchSync()
            driveSync()
        }
    }

    fun toggleStar(key: String) {
        stars.set(key, !stars.isStarred(key))
        publishItems(all)
        watchSync()   // a watch that lists the recording shows the star and offers no deletion for it
        driveSync(settle = STAR_SETTLE_MS)   // stars often come several in a row
    }

    /** The notes being deleted right now: without the question, a second tap on the bin can come before the note is gone. */
    private val deleting = mutableSetOf<String>()

    private fun delete(key: String) {
        fun show() = _state.update { it.copy(hidden = it.hidden - key) }
        val note = note(key) ?: run { show(); return }
        if (stars.isStarred(key)) { show(); showStarredHint(); return }
        val store = store() ?: run { show(); return }
        if (!deleting.add(key)) return
        if (player.state.value.key == key) player.release()
        val toTrash = _state.value.settings.trash
        viewModelScope.launch {
            try {
                val failure = withContext(Dispatchers.IO) {
                    runCatching { if (toTrash) store.moveToTrash(note) else store.delete(note) }.exceptionOrNull()
                }
                if (failure != null) {
                    _state.update { it.copy(message = text(R.string.error_delete, failure.message)) }
                }
                if (_state.value.selectedKey == key) select(null)
                readNotes(store)
                syncUnread()
                publish(all)
                if (failure == null) watchSync()   // the copy a watch kept goes too
                driveSync()
            } finally {
                deleting -= key
                show()
            }
        }
    }

    private var pendingJob: Job? = null

    /**
     * Deletes a note by hand (the bin, a swipe): it is out of the list at once, but its files are only touched after a moment,
     * in which [undoDelete] keeps it. A question before deleting comes before this.
     */
    fun deleteWithUndo(key: String) {
        // The list on screen, which at the start is still the kept one of this folder ([showKeptList]).
        if (_state.value.listedFolder != _state.value.settings.folderUri) return
        if (stars.isStarred(key)) { showStarredHint(); return }
        if (key in _state.value.hidden) return   // a second tap on the bin
        commitDelete()
        if (player.state.value.key == key) player.release()
        _state.update { it.copy(pendingDelete = key, hidden = it.hidden + key) }
        if (_state.value.selectedKey == key) select(null)
        pendingJob = viewModelScope.launch {
            kotlinx.coroutines.delay(UNDO_MS)
            commitDelete()
        }
    }

    /** The time for "Undo" is over: also when the next note is deleted, or the app leaves the screen. */
    private fun commitDelete() {
        val key = _state.value.pendingDelete ?: return
        pendingJob?.cancel()
        _state.update { it.copy(pendingDelete = null) }
        delete(key)
    }

    fun undoDelete() {
        val key = _state.value.pendingDelete ?: return
        pendingJob?.cancel()
        _state.update { it.copy(pendingDelete = null, hidden = it.hidden - key) }
    }

    /** A recording got its title while it waited to be deleted: it is still the one that goes. */
    private fun renamedWhilePending(from: String, to: String) = _state.update {
        if (from !in it.hidden) it
        else it.copy(pendingDelete = if (it.pendingDelete == from) to else it.pendingDelete, hidden = it.hidden - from + to)
    }

    /** Copies audio files from elsewhere into the folder; a single one is opened afterwards. */
    fun importAudio(uris: List<Uri>) {
        if (uris.isEmpty()) return
        val store = store() ?: run { _state.update { it.copy(message = text(R.string.import_failed, text(R.string.folder_lost))) }; return }
        viewModelScope.launch {
            _state.update { it.copy(message = text(R.string.importing)) }
            val results = withContext(Dispatchers.IO) {
                uris.map { uri -> runCatching { app.jotter.data.AudioImport.add(getApplication(), store, uri) } }
            }
            val added = results.mapNotNull { it.getOrNull() }
            val failed = results.firstNotNullOfOrNull { it.exceptionOrNull() }
            if (added.isNotEmpty()) {
                readNotes(store)
                syncUnread()
                publish(all)
                added.singleOrNull()?.let { launch.value = Launch.Open(it) }
            }
            _state.update {
                it.copy(message = if (failed != null) text(R.string.import_failed, failed.message.orEmpty())
                    else getApplication<Application>().resources.getQuantityString(R.plurals.imported, added.size, added.size))
            }
            if (added.isNotEmpty()) {
                refresh(process = true)
                if (!AppScreen.visible) handOver()   // back in the app that shared them
            }
        }
    }

    /** The open note went while text was typed into it: where that text is now. */
    fun showTypedTextKept() = _state.update { it.copy(message = text(R.string.open_note_gone_typed)) }

    /** Why delete does nothing on a starred note. */
    fun showStarredHint() = _state.update { it.copy(message = text(R.string.starred_delete)) }

    // --- Google Drive sync (optional, two-way; see cloud/DriveManager) ---

    /**
     * Refresh button and pull-to-refresh: rescans the folder, runs the Google Drive sync when it is on, then processes new
     * recordings (including ones the sync just downloaded). Returns once the scan and the sync are done; the processing that
     * follows shows its own progress bar. A second call while one is running just waits for it.
     */
    suspend fun refreshNow() {
        // Runs in the ViewModel's scope: leaving the list (which cancels the caller) must not cut a started Drive run short.
        val running = refreshRun?.takeIf { it.isActive } ?: viewModelScope.async {
            _refreshing.value = true
            try {
                refresh(process = false, sync = false)   // the sync follows right here
                job?.join()
                if (drive.enabled) {
                    lock.withLock {
                        val store = withContext(Dispatchers.IO) { store() } ?: return@withLock
                        drive.sync(store, _state.value.settings.trash, _state.value.settings.keepsOriginalsInDrive, fresh = true)
                    }
                }
            } finally {
                _refreshing.value = false
            }
            refresh(process = true, sync = false)   // synced a moment ago: again only when the processing changed something
        }.also { refreshRun = it }
        running.await()
    }
    private var refreshRun: kotlinx.coroutines.Deferred<Unit>? = null

    /** [refreshNow] without waiting for it (the refresh button). */
    fun refreshNowAsync() {
        viewModelScope.launch { refreshNow() }
    }

    /** The title, transcript or audio of a recording changed here, or it was deleted: a watch that kept the recording follows ([WatchReturn]). */
    private fun watchSync() = WatchReturn.request(getApplication())

    /**
     * Mirrors the audio folder with Google Drive, if the user signed in to Google. Waits for a running refresh or processing run.
     * With [settle] (milliseconds) it first waits for more of the same change, so that these go up together; every further
     * change starts the wait again.
     */
    fun driveSync(settle: Long = 0) {
        settleJob?.cancel()   // what waited so far goes with this one
        settleJob = null
        // Several changes in a row (stars, a rename, a refresh) while a run or a sync is busy: one sync for all of them, not one each.
        if (!drive.enabled || syncWaiting) return
        if (settle > 0) {
            settleJob = viewModelScope.launch {
                kotlinx.coroutines.delay(settle)
                settleJob = null   // from here on it is a sync like any other, not to be cancelled by the next change
                driveSync()
            }
            return
        }
        syncWaiting = true
        viewModelScope.launch {
            try { lock.lock() } catch (e: kotlinx.coroutines.CancellationException) { syncWaiting = false; throw e }
            val report = try {
                syncWaiting = false   // a change from here on is not seen by this sync any more: it gets the next one
                val store = withContext(Dispatchers.IO) { store() } ?: return@launch
                drive.sync(store, _state.value.settings.trash, _state.value.settings.keepsOriginalsInDrive)
            } finally { lock.unlock() }
            if ((report?.downloaded ?: 0) > 0) processArrived()
        }
    }

    /**
     * A sync brought files, and a new recording may be among them: it is processed now, not only when the app is opened the next
     * time. Only what the processing changes goes up again. Off screen the background worker does it, as for every new
     * recording (see [arrived]); the list follows by itself (see [DriveManager.localChanges]).
     */
    private fun processArrived() {
        if (AppScreen.visible) refresh(process = true, sync = false) else handOver()
    }

    private var pollJob: Job? = null
    private var shown = false

    /**
     * The app came on screen or left it. While it is on screen it looks at Drive as often as the settings say (every 2 minutes
     * unless changed, like the Windows app), so that what another device changed shows without leaving the app. Every sync is
     * such a look: the next one by the clock is due that time after the last sync ended, whatever started that one. Off screen
     * the background worker looks.
     */
    fun onScreen(visible: Boolean) {
        pollJob?.cancel()
        pollJob = null
        shown = visible
        if (!visible) {
            commitDelete()
            updater.left()
            if (job?.isActive == true || laterJob?.isActive == true || _state.value.audioBusy) handOver()
            // A star or an opened note still waits for its sync. Off screen Android may stop the app before that, so the
            // background worker brings it to Drive.
            if (settleJob?.isActive == true) {
                settleJob?.cancel()
                settleJob = null
                drive.syncInBackground()
            }
            return
        }
        updater.shown()
        editFailed.clear()   // the refresh of this opening (MainActivity.onStart) tries them again
        titlesFailed = false
        val every = _state.value.settings.drivePollOpen * 60_000L
        if (every <= 0) return   // "Manual only"
        pollJob = viewModelScope.launch {
            var wait = every   // coming on screen syncs by itself (see MainActivity.onStart)
            while (true) {
                kotlinx.coroutines.delay(wait)
                val since = android.os.SystemClock.elapsedRealtime() - drive.lastRun
                wait = if (drive.lastRun != 0L && since in 0 until every) every - since else { drivePoll(); every }
            }
        }
    }

    /**
     * The app is off screen with work left. Android may stop it within seconds; the background worker keeps it running until the
     * recording that is being processed is done, also on the phone, and until all that goes to the cloud service is, or does the
     * rest of that itself.
     */
    private fun handOver() {
        if (_state.value.let { it.settings.cloud.offScreen || it.status is Status.Working || it.audioBusy }) WearProcessWorker.start(getApplication())
    }

    /**
     * The look at Drive by the clock. Left out while Drive is off, the phone is offline, or something that ends with a sync of
     * its own is busy or waiting; also while a recording or an audio edit runs. With nothing new on Drive it costs one small
     * request and changes nothing here. What it brings is listed (see [DriveManager.localChanges]), and new recordings among it are processed.
     */
    private suspend fun drivePoll() {
        if (!drive.enabled || !online.value || syncWaiting || syncOwed || job?.isActive == true || refreshRun?.isActive == true) return
        if (drive.state.value.syncing || drive.state.value.needsSignIn || _state.value.audioBusy || Recorder.state.value.active) return
        if (!lock.tryLock()) return   // a processing run (here or in the background worker) is busy: it syncs when it is done
        val report = try {
            val store = withContext(Dispatchers.IO) { store() } ?: return
            drive.sync(store, _state.value.settings.trash, _state.value.settings.keepsOriginalsInDrive)
        } finally { lock.unlock() }
        if ((report?.downloaded ?: 0) > 0) processArrived()
    }

    /** [launchConsent] opens Google's account and consent screen; it is not called when access was already granted. */
    fun driveSignIn(launchConsent: (IntentSender) -> Unit) {
        viewModelScope.launch {
            val sender = drive.signIn()
            if (sender != null) launchConsent(sender) else driveSync()
        }
    }

    fun driveConsentResult(data: Intent?) {
        viewModelScope.launch { drive.consentResult(data); driveSync() }
    }

    fun driveSignOut() = drive.signOut()

    // --- Recently deleted ---

    private var trashOpen = false
    private var trashJob: Job? = null

    /** The screen opened: reads the folder. */
    fun openTrash() {
        trashOpen = true
        readTrash()
    }

    /** The screen is gone. What it showed is forgotten: it may be out of date when the screen opens the next time. */
    fun closeTrash() {
        trashOpen = false
        trashJob?.cancel()
        _state.update { it.copy(trash = null, trashFailed = false) }
    }

    /** What is on screen stays until the folder has been read. */
    private fun readTrash() {
        trashJob?.cancel()
        if (!trashOpen) return
        trashJob = viewModelScope.launch {
            val items = withContext(Dispatchers.IO) {
                runCatching { if (_state.value.settings.folderSet) checkNotNull(store()) { "No audio folder" }.listTrash() else emptyList() }
                    .onFailure { android.util.Log.w("Jotter", "Reading Recently deleted failed: ${it.message}") }
            }
            _state.update { it.copy(trash = items.getOrNull(), trashFailed = items.isFailure) }
        }
    }

    fun restore(item: TrashItem) = trashAction(R.string.error_trash_restore) { it.restore(item) }
    fun deleteForever(item: TrashItem) = trashAction(R.string.error_trash_delete) { it.deleteForever(item) }
    fun emptyTrash() = trashAction(R.string.error_trash_empty) { it.emptyTrash() }

    private fun trashAction(error: Int, action: (NoteStore) -> Unit) {
        val store = store() ?: return
        viewModelScope.launch {
            val failure = withContext(Dispatchers.IO) { runCatching { action(store) }.exceptionOrNull() }
            if (failure != null) _state.update { it.copy(message = text(error, failure.message)) }
            readTrash()
            readNotes(store)
            publish(all)
        }
    }

    // --- settings ---

    /** Moves the recordings of the folder [from] into the app's storage, which becomes the audio folder. */
    fun moveToAppStorage(from: String) {
        val to = app.jotter.data.AppStorage.uri(getApplication())
        if (from == to || _state.value.moving) return
        undoDelete()
        _state.update { it.copy(moving = true) }
        viewModelScope.launch {
            val result = lock.withLock {
                player.release()
                // First everything is copied while the old folder stays in use, then the app changes over, and only then the old
                // files go. Were they moved one by one, a Drive sync in between would take them for deleted. After a failure
                // before the change the old folder is as it was.
                runCatching {
                    val left = withContext(Dispatchers.IO) { app.jotter.data.FolderMove.copy(getApplication(), from, to) }
                    if (_state.value.settings.folderUri == from) {
                        withContext(Dispatchers.IO) {
                            unread.folderMoved(from, to)
                            app.jotter.data.WatchCopies(getApplication()).folderMoved(from, to, left)
                        }
                        updateSettings { it.copy(folderUri = to) }
                    }
                    check(_state.value.settings.folderUri == to) { "Audio folder changed during move" }
                    withContext(Dispatchers.IO) { app.jotter.data.FolderMove.finish(getApplication(), from, to) }
                }
            }
            result.onSuccess { done -> _state.update { it.copy(message = text(R.string.move_done, done.moved, done.left)) } }
                .onFailure { e -> _state.update { it.copy(message = text(R.string.move_failed, e.message)) } }
            _state.update { it.copy(moving = false) }
            refresh(process = true)
        }
    }

    fun useAppStorage() {
        updateSettings { it.copy(folderUri = app.jotter.data.AppStorage.uri(getApplication())) }
        refresh(process = true)
    }

    fun chooseFolder(uri: Uri) {
        val flags = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION
        getApplication<Application>().contentResolver.takePersistableUriPermission(uri, flags)
        updateSettings { it.copy(folderUri = uri.toString()) }
        refresh(process = true)
    }

    /**
     * The switch, the number or the unit of "Delete old recordings" was changed. When more would go than before (switched on,
     * or a shorter period) and recordings are that old already, the user is asked first, with their number ([UiState.oldAsk]).
     */
    fun setDeleteOld(on: Boolean, value: Int, unit: String) {
        val s = _state.value.settings
        val period = OldRecordings.clamp(value, unit)
        if (on == s.deleteOld && period == s.deleteOldValue && unit == s.deleteOldUnit) return
        val stricter = on && (!s.deleteOld || OldRecordings.isShorter(period, unit, s.deleteOldValue, s.deleteOldUnit, java.time.LocalDateTime.now()))
        if (!stricter) { applyDeleteOld(on, period, unit); return }
        viewModelScope.launch {
            val found = withContext(Dispatchers.IO) { runCatching { store()?.let { app.jotter.data.OldCleaner.find(it, period, unit, stars, drive.recordedDates()) } } }
            val failure = found.exceptionOrNull()
            // Without a count nobody can say what would go: the setting stays as it was.
            if (failure != null) { _state.update { it.copy(message = failure.message ?: failure.javaClass.simpleName) }; return@launch }
            val old = found.getOrNull()
            if (old != null && old.old.isNotEmpty()) _state.update { it.copy(oldAsk = OldAsk(on, period, unit, old.old.size, old.starred)) }
            else applyDeleteOld(on, period, unit)
        }
    }

    /** The answer to [UiState.oldAsk]. */
    fun answerDeleteOld(yes: Boolean) {
        val asked = _state.value.oldAsk ?: return
        _state.update { it.copy(oldAsk = null) }
        if (yes) applyDeleteOld(asked.on, asked.value, asked.unit)
    }

    private fun applyDeleteOld(on: Boolean, value: Int, unit: String) {
        // The change counts as the newest for all devices and takes effect right away.
        updateSettings { it.copy(deleteOld = on, deleteOldValue = value, deleteOldUnit = unit, deleteOldAt = maxOf(System.currentTimeMillis(), it.deleteOldAt + 1)) }
        app.jotter.data.OldCleaner.dueNow(getApplication())
        if (drive.enabled) driveSync() else refresh(process = false, sync = false)
    }

    /**
     * "Save transcripts as Google Docs": the change counts as the newest for all devices and takes effect right away.
     * [trash]: switched off, and the docs go to the Drive trash; the background worker does it when the app is closed or offline.
     */
    fun setDriveDocs(on: Boolean, trash: Boolean = false) {
        updateSettings { it.copy(driveDocs = on, driveDocsAt = maxOf(System.currentTimeMillis(), it.driveDocsAt + 1), driveDocsTrash = trash && !on) }
        driveSync()
        if (trash && !on) drive.syncInBackground()
    }

    fun updateSettings(change: (JotterSettings) -> JotterSettings) {
        // A sync may have taken over a shared setting from another device a moment ago: saving must not bring back the old value.
        val before = _state.value.settings.withShared(settingsStore.load())
        val next = change(before)
        settingsStore.save(next)
        if (next.drivePollOpen != before.drivePollOpen && shown) onScreen(true)
        if (next.drivePollBackground != before.drivePollBackground) drive.schedule()
        if (next.checkForUpdates != before.checkForUpdates || next.updateChannel != before.updateChannel) updater.settingsChanged()
        // A new clean-up period takes effect with the next refresh, not an hour later.
        if (next.backupPrune != before.backupPrune || next.backupPruneValue != before.backupPruneValue || next.backupPruneUnit != before.backupPruneUnit) lastPrune = 0L
        if (next.hideFromMedia != before.hideFromMedia || (next.hideFromMedia && next.folderUri != before.folderUri)) {
            viewModelScope.launch {
                withContext(Dispatchers.IO) {
                    runCatching {
                        if (next.folderSet) NoteStore(getApplication(), next.folderUri).takeIf { it.available }?.setHiddenFromMedia(next.hideFromMedia)
                    }
                }
            }
        }
        if (next.folderUri != before.folderUri) {
            // A pending deletion refers to a name in the old folder. Never apply it to a namesake in the new one.
            undoDelete()
            infoJob?.cancel()
            previews.clear()
            followed = null
            player.release()
            select(null)
            _state.update { it.copy(settings = next, notes = emptyList(), listedFolder = "", folderFailed = false, folderSince = System.currentTimeMillis()) }
        } else _state.update { it.copy(settings = next) }
        if (next.theme != before.theme || next.look != before.look || next.colors != before.colors) WatchLookSender.send(getApplication())
        if (next.theme != before.theme || next.colors != before.colors) Widgets.colorsChanged(getApplication())
        if (next.look != before.look && allFolder == next.folderUri) publish(all)   // the modern look shows how the transcripts begin
        // A provider that is needed from now on is asked about its key first; if it transcribes, what waits is processed after that.
        val added = next.cloud.providers - before.cloud.providers.toSet()
        added.forEach { checkProvider(it, thenProcess = true) }
        fun titles(s: JotterSettings) = listOf(s.cloud.titles, s.textProvider, s.textModels[s.textProvider], s.customUrl.takeIf { s.textProvider == ApiProvider.CUSTOM })
        val newTitles = titles(next) != titles(before)
        // The model and the address of an own server are typed: not a request for every letter.
        val typed = newTitles && next.textProvider == ApiProvider.CUSTOM && before.textProvider == ApiProvider.CUSTOM && next.cloud.titles == before.cloud.titles
        if (newTitles) titlesAnew()
        if (typed) titlesOnceTyped()
        fun speech(s: JotterSettings) = listOf(s.cloud.way, s.cloud.longOnly, s.provider.takeIf { s.cloud.cloudSpeech })
        if (speech(next) != speech(before) && !(next.provider in added && next.provider in _state.value.keys)) refresh(process = true)
        else if (newTitles && !typed) refresh(process = true, sync = false)   // what was missing for the titles may be there now
        if (next.customUrl != before.customUrl) checkProvider(ApiProvider.CUSTOM, thenProcess = true)
    }

    fun downloadSpeechModel() = ModelDownloadWorker.start(getApplication())

    fun cancelSpeechModel() = ModelDownloadWorker.cancel(getApplication())

    fun deleteSpeechModel() {
        ModelDownloadWorker.delete(getApplication())
        _state.update { it.copy(speech = ModelState()) }
    }

    fun saveKey(provider: ApiProvider, key: String) {
        secrets.setKey(provider, key)
        if (provider == _state.value.settings.textProvider) {
            titlesAnew()
            if (provider == ApiProvider.CUSTOM) titlesOnceTyped()
        }
        _state.update { it.copy(keys = savedKeys()) }
        checkProvider(provider, thenProcess = true)
    }

    /** [checkProvider] for the providers in use. */
    fun checkCloud() = _state.value.settings.cloud.providers.forEach { checkProvider(it) }

    /**
     * Asks a provider for its model list: that fills the model menus and shows whether the key is accepted (401 = rejected;
     * any other failure, such as being offline, says nothing about the key). With [thenProcess], waiting recordings are
     * processed after that, if it is the one that transcribes or writes the titles. A provider without a model list is not asked.
     */
    fun checkProvider(provider: ApiProvider, thenProcess: Boolean = false) {
        cloudJobs.remove(provider)?.cancel()
        val s = _state.value.settings
        _state.update { it.copy(keyStates = it.keyStates - provider, models = it.models - provider) }
        val askable = if (provider == ApiProvider.CUSTOM) s.customUrl.startsWith("https://") && s.customUrl.length > 8 else secrets.hasKey(provider)
        if (provider !in s.cloud.providers || !askable) return
        cloudJobs[provider] = viewModelScope.launch {
            if (ModelCatalog.canList(provider)) {
                val answer = withContext(Dispatchers.IO) { runCatching { ApiClient(s.endpoint(secrets, provider)).modelIds() } }
                val rejected = (answer.exceptionOrNull() as? ApiException)?.code == 401
                val key = if (answer.isSuccess) KeyState.Valid else if (rejected) KeyState.Rejected else KeyState.Unchecked
                _state.update { it.copy(keyStates = it.keyStates + (provider to key), models = it.models + (provider to answer.getOrDefault(emptyList()))) }
            }
            if (thenProcess && _state.value.let { provider == it.settings.provider && it.settings.cloud.cloudSpeech && it.canTranscribe }) refresh(process = true)
            else if (thenProcess && _state.value.let { it.settings.cloud.titles && provider == it.settings.textProvider }) {
                // An own server without a model list is asked once its fields rest (see [titlesOnceTyped]).
                val state = _state.value.keyStates[provider]
                if (state == KeyState.Valid || (state == KeyState.Unchecked && provider != ApiProvider.CUSTOM)) refresh(process = true, sync = false)
            }
        }
    }

    fun consumeMessage() = _state.update { it.copy(message = null) }

    private companion object {
        const val PURGE_EVERY_MS = 60L * 60 * 1000
        /** How long a sync after a star waits for the next star. */
        const val STAR_SETTLE_MS = 2000L
        /** The same after a note was opened for the first time: looking through several new notes takes longer. */
        const val READ_SETTLE_MS = 5000L
        /** How long the fields of an own server have to rest before the service is asked. */
        const val TYPING_MS = 2000L
        /** How long a recording written by another app is left alone: it may still be growing. */
        const val SETTLE_MS = NoteStore.SETTLE_MS
    }

    override fun onCleared() {
        WearProcessWorker.viewModels--
        player.release()
        updater.hold(AppUpdater.PLAYING, false)
    }
}
