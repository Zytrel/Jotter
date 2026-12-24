package app.jotter

import androidx.compose.foundation.lazy.rememberLazyListState

import android.app.Activity
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.compose.runtime.DisposableEffect
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.jotter.audio.Recorder
import app.jotter.data.JotterSettings
import app.jotter.ui.AboutScreen
import app.jotter.ui.AdvancedSettings
import app.jotter.ui.ProcessingSettings
import app.jotter.data.AudioAction
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.material.icons.filled.Replay
import app.jotter.ui.ReleaseNotesScreen
import app.jotter.ui.CloudSettings
import app.jotter.ui.FilesSettings
import app.jotter.ui.SettingsHome
import app.jotter.ui.SettingsPage
import app.jotter.ui.SettingsTitle
import app.jotter.ui.TrashScreen
import app.jotter.ui.TuningSettings
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.outlined.StarOutline
import app.jotter.ui.NoteInfoDialog
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.jotter.core.ApiProvider
import app.jotter.core.NoteNaming
import app.jotter.ui.DeleteDialog
import app.jotter.ui.NotesList
import app.jotter.ui.CloudIndicator
import app.jotter.ui.NotesTopBar
import app.jotter.ui.PlayerBar
import app.jotter.ui.Gold
import androidx.compose.foundation.BorderStroke
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.Key
import app.jotter.ui.RecordButton
import app.jotter.ui.RecordNotices
import app.jotter.ui.RecordScreen
import app.jotter.ui.Serif
import app.jotter.ui.formatDuration
import app.jotter.ui.rememberRecordStarter
import android.content.ActivityNotFoundException
import androidx.compose.foundation.background
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.TextButton
import androidx.compose.material.icons.filled.Autorenew
import androidx.compose.material.icons.filled.Share
import androidx.compose.material3.Surface
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.sp
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import app.jotter.ui.RenameDialog
import app.jotter.ui.SortOrder
import androidx.compose.foundation.layout.width

private enum class Screen { Main, Record, Detail, Settings, SettingsPage, Trash }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun JotterApp(vm: MainViewModel) {
    val state by vm.state.collectAsState()
    val drive by vm.drive.state.collectAsState()
    val online by vm.online.collectAsState()
    val refreshing by vm.refreshing.collectAsState()
    var screen by rememberSaveable { mutableStateOf(Screen.Main) }
    // Lives outside the screens, so the list is where it was after coming back from a note.
    val listState = rememberLazyListState()
    var page by rememberSaveable { mutableStateOf(SettingsPage.Tuning) }
    // Where "back" goes from the Recently deleted screen.
    var trashReturn by rememberSaveable { mutableStateOf(Screen.Main) }
    // Where "back" goes from a settings page: the settings list, or the note that led there.
    var pageReturn by rememberSaveable { mutableStateOf(Screen.Settings) }
    var query by rememberSaveable { mutableStateOf<String?>(null) }
    var sort by rememberSaveable { mutableStateOf(SortOrder.Newest) }
    val snackbar = remember { SnackbarHostState() }
    // Recordings may still be on their way: the folder is not read yet, or it is empty and Drive is filling it for the first time.
    val listLoading = !state.listed ||
        (state.notes.isEmpty() && (state.listStale || (drive.signedIn && drive.syncing && drive.lastSync <= state.folderSince)))

    LaunchedEffect(state.message) {
        state.message?.let { snackbar.showSnackbar(it); vm.consumeMessage() }
    }
    // A deleted note clears the selection: leave the detail screen.
    LaunchedEffect(state.selectedKey) { if (state.selectedKey == null && screen == Screen.Detail) screen = Screen.Main }

    ScreenBehaviour(vm, state.settings)

    // A running recording has the screen to itself; when it ends (saved or discarded), back to the list.
    val recording by Recorder.state.collectAsState()
    val recorder = rememberRecordStarter(vm.player)
    LaunchedEffect(recording.active) {
        if (recording.active) { if (screen == Screen.Main || screen == Screen.Detail) screen = Screen.Record }
        else if (screen == Screen.Record) screen = Screen.Main
    }

    // Both the toolbar and system Back leave the same editor. Keep its draft across settings visits. The draft belongs to the
    // note that is open, not to its name: a rename (by hand, or to the title found for it) must not throw the typed text away.
    var draft by rememberSaveable { mutableStateOf<String?>(null) }

    // A tap on a home screen widget: start a recording, or open a note as soon as the list knows it.
    val launch by vm.launch.collectAsState()
    // The note a widget asked for is on screen from the first frame, before the list is read and before it is selected below:
    // the list (or the note that was open) must not flash up first. Typed text that is not saved yet stays instead.
    val opening = (launch as? Launch.Open)?.takeUnless { screen == Screen.Detail && draft != null }
    val shown = if (opening != null) Screen.Detail else screen
    val detail = if (opening != null && state.selectedKey != opening.key) state.copy(selectedKey = opening.key, transcript = "", audio = null) else state
    LaunchedEffect(launch, state.notes, listLoading) {
        when (val wanted = launch) {
            null -> { }
            Launch.Record -> {
                vm.launch.value = null
                if (!recording.active) recorder.start()
            }
            is Launch.Open -> when {
                // Typed text that is not saved yet stays on screen: the tap only brought the app forward.
                screen == Screen.Detail && draft != null -> vm.launch.value = null
                state.notes.any { it.key == wanted.key } -> {
                    vm.select(wanted.key)
                    screen = Screen.Detail
                    vm.launch.value = null
                }
                // Renamed or deleted since the widget was drawn: the list is what there is to show.
                !listLoading -> vm.launch.value = null
                else -> { }   // the list is still being read
            }
        }
    }
    var confirmDiscard by remember { mutableStateOf(false) }
    LaunchedEffect(state.selectedKey) { if (state.selectedKey == null) { draft = null; confirmDiscard = false } }
    LaunchedEffect(state.transcript) { if (draft == state.transcript) draft = null }
    fun back() {
        // Back while a note from a widget still waits for the list: to where the app was (the list after a fresh start).
        if (opening != null) { vm.launch.value = null; return }
        when (screen) {
            // The player lives on the note's screen: nothing keeps playing unseen.
            Screen.Detail -> {
                if (draft != null && draft != state.transcript) {
                    confirmDiscard = true
                    return
                }
                vm.player.pause()
                vm.select(null)
                screen = Screen.Main
            }
            Screen.SettingsPage -> { screen = pageReturn; pageReturn = Screen.Settings }
            Screen.Trash -> screen = trashReturn
            else -> screen = Screen.Main
        }
    }
    BackHandler(enabled = screen != Screen.Main || opening != null) { back() }
    BackHandler(enabled = screen == Screen.Main && query != null) { query = null }

    if (confirmDiscard) {
        AlertDialog(
            onDismissRequest = { confirmDiscard = false },
            title = { Text(stringResource(R.string.discard_transcript_changes)) },
            confirmButton = {
                TextButton(onClick = { confirmDiscard = false; draft = null; back() }) {
                    Text(stringResource(R.string.discard))
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmDiscard = false }) { Text(stringResource(R.string.keep_editing)) }
            },
        )
    }

    Scaffold(
        snackbarHost = { SnackbarHost(snackbar) },
        topBar = {
            Column {
                when (shown) {
                    Screen.Record -> { }
                    Screen.Main -> NotesTopBar(
                        count = if (listLoading) null else state.notes.size,
                        query = query,
                        onQuery = { query = it },
                        sort = sort,
                        onSort = { sort = it },
                        cloud = CloudIndicator.of(drive, online),
                        refreshing = refreshing,
                        onRefresh = { vm.refreshNowAsync() },
                        onCloud = { page = SettingsPage.Files; screen = Screen.SettingsPage },
                        onProcess = if (state.cloudReady) { { vm.refresh(process = true) } } else null,
                        onTrash = { trashReturn = Screen.Main; screen = Screen.Trash },
                        onSettings = { screen = Screen.Settings },
                    )
                    Screen.Detail -> NoteTopBar(detail, vm, audioMark = drive.audio[detail.selected?.fileName]?.letters.orEmpty(), onBack = { back() })
                    else -> TopAppBar(
                        title = {
                            Text(
                                when (shown) {
                                    Screen.Settings -> stringResource(R.string.settings)
                                    Screen.SettingsPage -> SettingsTitle(page)
                                    else -> stringResource(R.string.recently_deleted)
                                },
                            )
                        },
                        navigationIcon = {
                            IconButton(onClick = { back() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
                        },
                    )
                }
                if (shown == Screen.Main || shown == Screen.Detail) ProcessingBar(state.status)
            }
        },
        bottomBar = { if (shown == Screen.Detail) PlayerBar(vm.player, working = state.audioBusy) },
    ) { padding ->
        Box(Modifier.padding(padding).fillMaxSize()) {
            when (shown) {
                Screen.Main -> Box(Modifier.fillMaxSize()) {
                    Column(Modifier.fillMaxSize()) {
                        FolderHints(state, onSettings = { page = SettingsPage.Files; screen = Screen.SettingsPage })
                        NotesList(state, vm, listLoading, query.orEmpty(), sort, listState, onOpen = { draft = null; vm.select(it); screen = Screen.Detail })
                    }
                    Column(Modifier.align(Alignment.BottomCenter).padding(bottom = 24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        Surface(color = MaterialTheme.colorScheme.surfaceContainer, shape = RoundedCornerShape(12.dp), modifier = Modifier.padding(horizontal = 16.dp)) {
                            RecordNotices(recorder.denied, Modifier.padding(start = 16.dp, end = 8.dp, top = 12.dp))
                        }
                        Spacer(Modifier.size(12.dp))
                        RecordButton(recording.active, onClick = { if (recording.active) screen = Screen.Record else recorder.start() })
                    }
                }
                Screen.Record -> RecordScreen()
                Screen.Detail -> NoteDetail(
                    detail, vm, if (opening != null) detail.transcript else draft ?: state.transcript,
                    // Nothing is typed into a note that is not there yet.
                    onEdit = { text -> if (opening == null) draft = text.takeUnless { it == state.transcript } },
                    audioMark = drive.audio[detail.selected?.fileName]?.letters.orEmpty(),
                    onCloudSettings = { page = SettingsPage.Cloud; pageReturn = Screen.Detail; screen = Screen.SettingsPage },
                    // Until the list is read the note has only the name the widget gave.
                    pendingTitle = opening?.key?.let { if (NoteNaming.isAlreadyNamed(it)) NoteNaming.titleOf(it) else it }.orEmpty(),
                )
                Screen.Settings -> SettingsHome(onOpen = { page = it; screen = Screen.SettingsPage })
                Screen.SettingsPage -> when (page) {
                    SettingsPage.Tuning -> TuningSettings(state, vm)
                    SettingsPage.Processing -> ProcessingSettings(state, vm)
                    SettingsPage.Files -> FilesSettings(
                        state, vm,
                        onTrash = { trashReturn = Screen.SettingsPage; screen = Screen.Trash },
                    )
                    SettingsPage.Advanced -> AdvancedSettings(state, vm)
                    SettingsPage.Cloud -> CloudSettings(state, vm)
                    SettingsPage.About -> AboutScreen()
                    SettingsPage.ReleaseNotes -> ReleaseNotesScreen()
                }
                Screen.Trash -> TrashScreen(state, vm)
            }
        }
    }
}

/** The window-level settings: dim the screen while recording or playing, stop playback when the app leaves the screen. */
@Composable
private fun ScreenBehaviour(vm: MainViewModel, settings: JotterSettings) {
    val context = LocalContext.current
    val playing by vm.player.state.collectAsState()
    val recording by Recorder.state.collectAsState()
    val dim = settings.dimScreen && (playing.playing || recording.active)
    DisposableEffect(dim) {
        val window = (context as? Activity)?.window
        if (dim && window != null) window.attributes = window.attributes.also { it.screenBrightness = DIMMED }
        onDispose {
            if (window != null) window.attributes = window.attributes.also { it.screenBrightness = WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE }
        }
    }
    LifecycleEventEffect(Lifecycle.Event.ON_STOP) { if (!settings.backgroundPlayback) vm.player.pause() }
}

private const val DIMMED = 0.03f

@Composable
private fun ProcessingBar(status: Status) {
    if (status !is Status.Working) return
    Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp)
        Spacer(Modifier.size(12.dp))
        Text(stringResource(R.string.processing, status.done + 1, status.total), style = MaterialTheme.typography.bodySmall)
    }
}

@Composable
private fun FolderHints(state: UiState, onSettings: () -> Unit) {
    if (!state.settings.folderSet || state.folderLost) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(stringResource(if (state.folderLost) R.string.folder_lost else R.string.no_folder))
            Button(onClick = onSettings) { Text(stringResource(R.string.choose_folder)) }
        }
    }
}

/** Back, and what can be done with the open note: transcribe again, info, share, delete. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun NoteTopBar(state: UiState, vm: MainViewModel, audioMark: String, onBack: () -> Unit) {
    val context = LocalContext.current
    val note = state.selected
    var deleteOpen by remember { mutableStateOf(false) }
    var infoOpen by remember(state.selectedKey) { mutableStateOf(false) }
    TopAppBar(
        title = { },
        navigationIcon = {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
        },
        actions = {
            // Transcribing again needs the cloud service: without it (switched off, or no usable key) the action is not offered.
            if (state.cloudReady) {
                IconButton(onClick = { vm.retranscribe() }, enabled = note != null && state.status == Status.Idle) {
                    Icon(Icons.Filled.Autorenew, stringResource(R.string.retranscribe))
                }
            }
            IconButton(onClick = { note?.let { vm.toggleStar(it.key) } }, enabled = note != null) {
                if (note?.starred == true) Icon(Icons.Filled.Star, stringResource(R.string.star_remove), tint = Gold)
                else Icon(Icons.Outlined.StarOutline, stringResource(R.string.star_add))
            }
            IconButton(onClick = { infoOpen = true }, enabled = note != null) { Icon(Icons.Outlined.Info, stringResource(R.string.info)) }
            IconButton(
                onClick = {
                    val intent = note?.let { vm.shareIntent(it.key) }
                    if (intent != null) try { context.startActivity(intent) } catch (_: ActivityNotFoundException) { }
                },
                enabled = note != null,
            ) { Icon(Icons.Filled.Share, stringResource(R.string.share)) }
            IconButton(onClick = { if (note?.starred == true) vm.showStarredHint() else deleteOpen = true }, enabled = note != null) { Icon(Icons.Filled.Delete, stringResource(R.string.delete)) }
        },
    )
    if (infoOpen && note != null) {
        val file = vm.note(note.key)
        // As the note's status line says it: measured, or else what Drive knows.
        val done = listOfNotNull(
            R.string.audio_declicked.takeIf { state.audio?.declicked ?: ('D' in audioMark) },
            R.string.audio_normalized.takeIf { state.audio?.normalized ?: ('N' in audioMark) },
            R.string.audio_trimmed.takeIf { state.audio?.trimmed ?: ('T' in audioMark) },
        )
        if (file != null) NoteInfoDialog(file, note.recordedAt, state.settings.folderUri, done) { infoOpen = false }
    }
    if (deleteOpen && note != null) {
        DeleteDialog(note.title, toTrash = state.settings.trash, onDismiss = { deleteOpen = false }) { vm.player.pause(); vm.delete(note.key) }
    }
}

/**
 * The audio state of the open note on its own line below the date: what was done (De-clicked, Volume normalized, Trimmed) and,
 * in gold, what can still be done (a tap runs it; with "De-click" on in Processing, Normalize and Trim filter the clicks first),
 * plus Restore once Jotter keeps the original. Until the note is measured, only the states known from Drive are shown.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AudioLine(state: UiState, vm: MainViewModel, audioMark: String) {
    val audio = state.audio
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val style = MaterialTheme.typography.bodySmall
    var confirm by remember(state.selectedKey) { mutableStateOf<AudioAction?>(null) }
    var confirmOpen by remember(state.selectedKey) { mutableStateOf(false) }
    // (text, action to run, or null when it is done)
    val items = if (audio == null) listOfNotNull(
        if ('D' in audioMark) stringResource(R.string.audio_declicked) to null else null,
        if ('N' in audioMark) stringResource(R.string.audio_normalized) to null else null,
        if ('T' in audioMark) stringResource(R.string.audio_trimmed) to null else null,
    ) else listOfNotNull(
        when {
            audio.declicked -> stringResource(R.string.audio_declicked) to null
            audio.offers(AudioAction.Declick) -> stringResource(R.string.audio_declick) to AudioAction.Declick
            else -> null
        },
        if (audio.normalized) stringResource(R.string.audio_normalized) to null else stringResource(R.string.audio_normalize) to AudioAction.Normalize,
        when {
            audio.trimmed -> stringResource(R.string.audio_trimmed) to null
            audio.offers(AudioAction.Trim) -> stringResource(R.string.audio_trim) to AudioAction.Trim
            else -> null
        },
    )
    if (items.isEmpty() && audio?.canRestore != true) return
    fun run(action: AudioAction) {
        if (vm.editLosesOriginal()) { confirm = action; confirmOpen = true } else vm.editAudio(action)
    }
    FlowRow(Modifier.fillMaxWidth().padding(top = 2.dp), verticalArrangement = Arrangement.Center) {
        items.forEachIndexed { i, (text, action) ->
            if (i > 0) Text("  ·  ", style = style, color = muted, modifier = Modifier.align(Alignment.CenterVertically))
            if (action == null) Text(text, style = style, color = muted, modifier = Modifier.align(Alignment.CenterVertically))
            else Text(
                text, style = style, color = if (state.audioBusy) muted else Gold,
                modifier = Modifier.align(Alignment.CenterVertically).clickable(enabled = !state.audioBusy) { run(action) },
            )
        }
        if (state.audioBusy) {
            Spacer(Modifier.size(8.dp))
            CircularProgressIndicator(Modifier.size(14.dp).align(Alignment.CenterVertically), strokeWidth = 2.dp, color = Gold)
        } else if (audio?.canRestore == true) {
            IconButton(onClick = { vm.editAudio(null) }, modifier = Modifier.size(28.dp).align(Alignment.CenterVertically)) {
                Icon(Icons.Filled.Replay, stringResource(R.string.audio_restore), Modifier.size(18.dp), tint = muted)
            }
        }
    }
    val pending = confirm
    if (confirmOpen && pending != null) {
        AlertDialog(
            onDismissRequest = { confirmOpen = false },
            text = { Text(stringResource(R.string.audio_edit_backup)) },
            confirmButton = { TextButton(onClick = { confirmOpen = false; vm.editAudio(pending, keepOriginal = true) }) { Text(stringResource(R.string.audio_edit_backup_yes)) } },
            dismissButton = { TextButton(onClick = { confirmOpen = false }) { Text(stringResource(R.string.cancel)) } },
        )
    }
}

/** One note: when it was recorded, its title (a tap renames it) and the transcript, which can be edited in place. */
@Composable
private fun NoteDetail(
    state: UiState, vm: MainViewModel, text: String, onEdit: (String) -> Unit,
    audioMark: String, onCloudSettings: () -> Unit,
    /** Shown as the title while the note itself is not known yet. */
    pendingTitle: String = "",
) {
    val note = state.selected
    var renameOpen by remember { mutableStateOf(false) }
    val locale = LocalConfiguration.current.locales[0]
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val meta = remember(note?.recordedAt, note?.durationMs, locale) {
        if (note == null) "" else listOfNotNull(
            DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
                .format(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault())),
            note.durationMs?.let { formatDuration(it) },
        ).joinToString("  ·  ")
    }
    val renameLabel = stringResource(R.string.rename)
    val transcriptLabel = stringResource(R.string.transcript)
    val transcriptStyle = TextStyle(fontFamily = Serif, fontSize = 18.sp, lineHeight = 28.sp, color = MaterialTheme.colorScheme.onSurface)

    Column(Modifier.fillMaxSize().padding(horizontal = 20.dp)) {
        Text(meta, style = MaterialTheme.typography.bodySmall, color = muted)
        AudioLine(state, vm, audioMark)
        Text(
            note?.title ?: pendingTitle,
            Modifier.fillMaxWidth().padding(top = 6.dp).clickable(enabled = note != null, onClickLabel = renameLabel) { renameOpen = true },
            style = MaterialTheme.typography.headlineSmall,
        )
        Box(Modifier.padding(top = 14.dp, bottom = 14.dp).size(width = 40.dp, height = 2.dp).background(Gold))
        note?.error?.let { Text(it, Modifier.padding(bottom = 8.dp), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
        // Why this note has no transcript yet, as a card that leads to where it is fixed.
        val keyProblem = when {
            note == null || note.named || !state.settings.useCloud || state.settings.provider == ApiProvider.CUSTOM -> null
            !state.hasKey -> stringResource(R.string.key_missing, state.settings.provider.displayName)
            state.keyState == KeyState.Rejected -> stringResource(R.string.key_rejected, state.settings.provider.displayName)
            else -> null
        }
        if (keyProblem != null) {
            Surface(
                onClick = onCloudSettings,
                modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp),
                shape = RoundedCornerShape(12.dp),
                color = Gold.copy(alpha = 0.12f),
                border = BorderStroke(1.dp, Gold.copy(alpha = 0.55f)),
            ) {
                Row(Modifier.padding(start = 14.dp, end = 8.dp, top = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.Key, null, Modifier.size(20.dp), tint = Gold)
                    Spacer(Modifier.size(12.dp))
                    Text(keyProblem, Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
                    Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, stringResource(R.string.settings_cloud), tint = Gold)
                }
            }
        }
        BasicTextField(
            value = text,
            onValueChange = onEdit,
            modifier = Modifier.fillMaxWidth().weight(1f).semantics { contentDescription = transcriptLabel },
            textStyle = transcriptStyle,
            cursorBrush = SolidColor(Gold),
            decorationBox = { field ->
                Box {
                    if (text.isEmpty()) Text(transcriptLabel, style = transcriptStyle, color = muted)
                    field()
                }
            },
        )
        if (text != state.transcript) {
            Button(onClick = { vm.saveTranscript(text) }, Modifier.align(Alignment.End).padding(vertical = 8.dp)) { Text(stringResource(R.string.save)) }
        }
    }

    val key = state.selectedKey ?: return
    if (renameOpen) RenameDialog(note?.title.orEmpty(), onDismiss = { renameOpen = false }) { vm.rename(key, it) }
}
