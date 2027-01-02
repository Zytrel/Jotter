package app.jotter

import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.material.icons.filled.Autorenew
import androidx.compose.material3.HorizontalDivider
import app.jotter.ui.RecordButton
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.DropdownMenu
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.filled.AttachFile
import androidx.compose.material.icons.filled.Description
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Share
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.foundation.Image
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.VerticalDivider
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.layout.layout
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.constrainHeight
import androidx.compose.ui.unit.constrainWidth
import app.jotter.core.SpeechWay
import app.jotter.core.Panes
import app.jotter.ui.GeminiCreditCard
import app.jotter.ui.OnPrimaryFill
import app.jotter.ui.Primary
import app.jotter.ui.PrimaryFill
import app.jotter.ui.PrimaryText
import app.jotter.ui.SecondaryText

import android.app.Activity
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.material.icons.filled.GraphicEq
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material3.AssistChip
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.ListItem
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarResult
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.style.TextOverflow
import app.jotter.ui.SyncSettings
import app.jotter.ui.WelcomeScreen
import app.jotter.ui.welcomeOpen
import app.jotter.ui.tick
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.DisposableEffect
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.foundation.ScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.jotter.audio.Recorder
import app.jotter.data.JotterSettings
import app.jotter.ui.AboutScreen
import app.jotter.ui.AdvancedSettings
import app.jotter.ui.ProcessingSettings
import app.jotter.data.AudioAction
import app.jotter.data.AudioEditor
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
import app.jotter.ui.UpdateDialogs
import app.jotter.ui.UiSettings
import app.jotter.ui.UpdatesSettings
import app.jotter.update.AppUpdater
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.outlined.StarOutline
import app.jotter.ui.NoteInfoDialog
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import app.jotter.ui.Button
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
import androidx.compose.runtime.derivedStateOf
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
import app.jotter.core.OwedTitle
import app.jotter.core.TextFollow
import app.jotter.data.Timings
import app.jotter.ui.DeleteDialog
import app.jotter.ui.NotesList
import app.jotter.ui.CloudIndicator
import app.jotter.ui.NotesFilterRow
import app.jotter.ui.NotesTopBar
import androidx.compose.ui.platform.LocalFocusManager
import app.jotter.ui.PlayerBar
import app.jotter.ui.Secondary
import app.jotter.ui.ModernLook
import androidx.compose.foundation.BorderStroke
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.Key
import app.jotter.ui.RecordNotices
import app.jotter.ui.RecordScreen
import app.jotter.ui.Serif
import app.jotter.ui.TranscriptField
import app.jotter.ui.formatDuration
import app.jotter.ui.owedTitleText
import app.jotter.ui.rememberRecordStarter
import android.content.ActivityNotFoundException
import android.content.ComponentName
import android.content.Intent
import app.jotter.share.LastShare
import app.jotter.share.ShareKind
import app.jotter.share.ShareTarget
import android.os.TransactionTooLargeException
import androidx.compose.foundation.background
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import app.jotter.ui.TextButton
import androidx.compose.material3.Surface
import androidx.compose.ui.platform.LocalConfiguration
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

/** How long the right pane takes to fade from one thing to the next (note, recording, settings). */
private const val PANE_FADE_MS = 180

/**
 * The whole app. A phone shows one thing at a time: the list, a note, the recording, the settings. A window from
 * [Panes.TWO_PANES_FROM] dp on (tablet, unfolded foldable, phone held sideways) keeps the list on the left, as the Windows app
 * does, and shows everything else to its right.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun JotterApp(vm: MainViewModel) {
    val state by vm.state.collectAsState()
    val drive by vm.drive.state.collectAsState()
    val online by vm.online.collectAsState()
    val refreshing by vm.refreshing.collectAsState()
    val windowWidth = LocalConfiguration.current.screenWidthDp
    val panes = Panes.twoPanes(windowWidth)
    val modern = ModernLook
    val listWidth = Panes.listWidth(windowWidth).dp
    // Wide enough for the settings categories and the chosen page side by side.
    val settingsBeside = Panes.settingsSideBySide(windowWidth)
    var stored by rememberSaveable { mutableStateOf(Screen.Main) }
    // Beside the list there is always room for the chosen note: it shows wherever a phone would show the list alone.
    val screen = if (panes && stored == Screen.Main && state.selectedKey != null) Screen.Detail else stored
    // That note is what is on screen then: turned upright (one pane again) the phone goes on showing it, with its player.
    // It used to show the list alone there, and a recording that was playing went on unseen.
    LaunchedEffect(panes, stored, state.selectedKey) { if (panes && stored == Screen.Main && state.selectedKey != null) stored = Screen.Detail }
    // Lives outside the screens, so the list is where it was after coming back from a note.
    val listState = rememberLazyListState()
    var page by rememberSaveable { mutableStateOf(SettingsPage.Ui) }
    // Where "back" goes from the Recently deleted screen.
    var trashReturn by rememberSaveable { mutableStateOf(Screen.Main) }
    // Where "back" goes from a settings page: the settings list, or the note that led there.
    var pageReturn by rememberSaveable { mutableStateOf(Screen.Settings) }
    var query by rememberSaveable { mutableStateOf("") }
    var unreadOnly by rememberSaveable { mutableStateOf(false) }
    var starredOnly by rememberSaveable { mutableStateOf(false) }
    var longOnly by rememberSaveable { mutableStateOf(false) }
    // Opened from the filtered list beside it: the note stays listed although it is read now, until a filter is switched.
    var keepOpen by rememberSaveable { mutableStateOf(false) }
    val focus = LocalFocusManager.current
    var sort by rememberSaveable { mutableStateOf(SortOrder.Newest) }
    val snackbar = remember { SnackbarHostState() }
    // Recordings may still be on their way: the folder is not read yet, or it is empty and Drive is filling it for the first time.
    val listLoading = !state.listed ||
        (state.notes.isEmpty() && (state.listStale || (drive.signedIn && drive.syncing && drive.lastSync <= state.folderSince)))

    LaunchedEffect(state.message) {
        state.message?.let { snackbar.showSnackbar(it); vm.consumeMessage() }
    }
    // A deleted note clears the selection: leave the detail screen.
    // Also when it went while the settings stood above it. Asked of the view model: a note being opened is known there first.
    LaunchedEffect(state.selectedKey, screen) { if (screen == Screen.Detail && vm.state.value.selectedKey == null) stored = Screen.Main }

    ScreenBehaviour(vm, state.settings)

    // A running recording has the screen (beside the list: the right pane) to itself; when it ends (saved or discarded), back
    // to the list, or beside it to the note that was open.
    // Only whether one runs: its level and time change ten times a second, and the whole app would be drawn anew for each.
    val recorderState = Recorder.state.collectAsState()
    val recordingNow by remember { derivedStateOf { recorderState.value.active } }
    val recorder = rememberRecordStarter(vm.player)
    LaunchedEffect(recordingNow) {
        if (recordingNow) { if (screen == Screen.Main || screen == Screen.Detail) stored = Screen.Record }
        else if (screen == Screen.Record) stored = Screen.Main
    }
    // Beside the list the settings and the recording take the note's place: nothing keeps playing unseen there either.
    LaunchedEffect(panes, screen) { if (panes && screen != Screen.Detail) vm.player.pause() }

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
    val held = remember { mutableStateOf(detail to "") }
    if (detail.selected != null) held.value = detail to (if (opening != null) detail.transcript else draft ?: state.transcript)
    LaunchedEffect(launch, state.notes, listLoading) {
        when (val wanted = launch) {
            null -> { }
            Launch.AddAudio -> { }   // below, where the file selection is
            Launch.Record -> {
                vm.launch.value = null
                if (!recordingNow) recorder.start()
            }
            is Launch.Open -> when {
                // Typed text that is not saved yet stays on screen: the tap only brought the app forward.
                screen == Screen.Detail && draft != null -> vm.launch.value = null
                state.notes.any { it.key == wanted.key } -> {
                    vm.select(wanted.key)
                    stored = Screen.Detail
                    vm.launch.value = null
                }
                // Renamed or deleted since the widget was drawn: the list is what there is to show.
                !listLoading -> vm.launch.value = null
                else -> { }   // the list is still being read
            }
        }
    }
    // An update ends the app: not while there is typed text to lose.
    val unsaved = draft != null
    DisposableEffect(unsaved) {
        vm.updater.hold(AppUpdater.UNSAVED, unsaved)
        onDispose { vm.updater.hold(AppUpdater.UNSAVED, false) }
    }
    var confirmDiscard by remember { mutableStateOf(false) }
    // The note to open once the typed text of the open one is discarded; null when the question came from going back.
    var openAfterDiscard by remember { mutableStateOf<String?>(null) }
    val clipboard = LocalClipboardManager.current
    LaunchedEffect(state.selectedKey) {
        if (state.selectedKey == null) {
            // The recording was deleted elsewhere while text was being typed: there is nothing left to save it to.
            draft?.takeIf { state.gone && it.isNotBlank() }?.let { clipboard.setText(AnnotatedString(it)); vm.showTypedTextKept() }
            draft = null
            confirmDiscard = false
            openAfterDiscard = null
        }
    }
    LaunchedEffect(state.transcript) { if (draft == state.transcript) draft = null }
    fun back() {
        // Back while a note from a widget still waits for the list: to where the app was (the list after a fresh start).
        if (opening != null) { vm.launch.value = null; return }
        when (screen) {
            // The player lives on the note's screen: nothing keeps playing unseen.
            Screen.Detail -> {
                if (draft != null && draft != state.transcript) {
                    openAfterDiscard = null
                    confirmDiscard = true
                    return
                }
                vm.player.pause()
                vm.select(null)
                stored = Screen.Main
            }
            // Side by side, the categories are no step of their own to go back to.
            Screen.SettingsPage -> if (settingsBeside && pageReturn == Screen.Settings) stored = Screen.Main else { stored = if (pageReturn == Screen.Detail && state.selectedKey == null) Screen.Main else pageReturn; pageReturn = Screen.Settings }
            Screen.Trash -> stored = trashReturn
            else -> stored = Screen.Main
        }
    }
    // A tap in the list. Beside the note the list stays in reach while text is typed: that text is not dropped without asking.
    fun open(key: String) {
        focus.clearFocus()   // done searching: the keyboard makes room for the note
        val unsaved = draft != null && draft != state.transcript
        when {
            unsaved && key == state.selectedKey -> stored = Screen.Detail
            unsaved -> { openAfterDiscard = key; confirmDiscard = true }
            else -> { draft = null; keepOpen = true; vm.select(key); stored = Screen.Detail }
        }
    }
    BackHandler(enabled = screen != Screen.Main || opening != null) { back() }

    // A deleted recording can be brought back while the message stands.
    val undoLabel = stringResource(R.string.undo)
    val deletedText = state.pendingDelete?.let { key -> stringResource(R.string.note_deleted, state.notes.firstOrNull { it.key == key }?.title ?: key) }
    LaunchedEffect(state.pendingDelete) {
        if (state.pendingDelete != null && deletedText != null) {
            snackbar.currentSnackbarData?.dismiss()   // another message would leave no time for "Undo"
            val answer = snackbar.showSnackbar(deletedText, undoLabel, duration = SnackbarDuration.Indefinite)
            if (answer == SnackbarResult.ActionPerformed) vm.undoDelete()
        }
    }

    val context = LocalContext.current
    var welcome by rememberSaveable { mutableStateOf(welcomeOpen(context, state)) }
    // A recording started from a widget comes first.
    if (welcome && !recordingNow) {
        WelcomeScreen(state, vm) { cloud ->
            welcome = false
            if (cloud) { page = SettingsPage.Cloud; pageReturn = Screen.Main; stored = Screen.SettingsPage }
        }
        return
    }
    // Not over a recording, nor over text that is being typed.
    if (AppUpdater.AVAILABLE && !recordingNow && !(screen == Screen.Detail && unsaved)) UpdateDialogs(vm.updater)
    val importer = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { vm.importAudio(it) }
    val addAudio = { importer.launch(arrayOf("audio/*", "application/ogg")) }
    LaunchedEffect(launch) {
        if (launch == Launch.AddAudio) {
            vm.launch.value = null
            addAudio()
        }
    }
    val view = LocalView.current

    if (confirmDiscard) {
        AlertDialog(
            onDismissRequest = { confirmDiscard = false; openAfterDiscard = null },
            title = { Text(stringResource(R.string.discard_transcript_changes)) },
            confirmButton = {
                TextButton(
                    onClick = {
                        val next = openAfterDiscard
                        confirmDiscard = false
                        openAfterDiscard = null
                        draft = null
                        if (next != null) { keepOpen = true; vm.select(next); stored = Screen.Detail } else back()
                    },
                ) {
                    Text(stringResource(R.string.discard))
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmDiscard = false; openAfterDiscard = null }) { Text(stringResource(R.string.keep_editing)) }
            },
        )
    }

    // The pieces both layouts are made of.
    val listBar: @Composable (Dp?) -> Unit = { paneWidth ->
        NotesTopBar(
            count = if (listLoading) null else state.notes.count { it.key !in state.hidden },
            sort = sort,
            onSort = { sort = it },
            cloud = CloudIndicator.of(drive, online),
            refreshing = refreshing,
            onRefresh = { vm.refreshNowAsync() },
            onCloud = { page = SettingsPage.Sync; stored = Screen.SettingsPage },
            onProcess = if (state.canTranscribe) { { vm.refresh(process = true) } } else null,
            onTrash = { trashReturn = Screen.Main; stored = Screen.Trash },
            onSettings = { stored = Screen.Settings },
            onImport = addAudio,
            paneWidth = paneWidth,
        )
        // Without a folder there is no list to look through.
        if (state.settings.folderSet && !state.folderLost) {
            fun filter(change: () -> Unit) {
                keepOpen = false
                change()
                listState.requestScrollToItem(0)
            }
            NotesFilterRow(
                query = query,
                onQuery = { query = it },
                unread = state.notes.count { it.unread && it.key !in state.hidden },
                unreadOnly = unreadOnly,
                onUnreadOnly = { on -> filter { unreadOnly = on } },
                starredOnly = starredOnly,
                onStarredOnly = { on -> filter { starredOnly = on } },
                longOnly = longOnly,
                onLongOnly = { on -> filter { longOnly = on } },
                onAll = { filter { unreadOnly = false; starredOnly = false; longOnly = false } },
                sort = sort,
                onSort = { sort = it },
                listWidth = paneWidth ?: windowWidth.dp,
                inPane = paneWidth != null,
                backClears = screen == Screen.Main,
            )
        }
    }
    // Beside a running recording the list steps back, and its record button makes room for the recording's own buttons.
    val besideRecording = panes && shown == Screen.Record
    val listAlpha by animateFloatAsState(if (besideRecording) 0.45f else 1f, tween(PANE_FADE_MS), label = "list")
    val list = @Composable {
        Box(Modifier.fillMaxSize()) {
            Column(Modifier.fillMaxSize().alpha(listAlpha)) {
                FolderHints(state, onSettings = { page = SettingsPage.Files; stored = Screen.SettingsPage })
                NotesList(
                    state, vm, listLoading, query, sort, listState,
                    unreadOnly, starredOnly, longOnly,
                    keepKey = state.selectedKey.takeIf { panes && keepOpen },
                    inPane = panes,
                    selectedKey = if (shown == Screen.Detail) detail.selectedKey else null,
                    onOpen = { open(it) },
                )
            }
            // Steps up while a message stands at the bottom.
            val lift by animateDpAsState(if (snackbar.currentSnackbarData != null) 72.dp else 0.dp, label = "lift")
            if (!modern) Column(Modifier.align(Alignment.BottomCenter).padding(bottom = 24.dp + lift), horizontalAlignment = Alignment.CenterHorizontally) {
                Surface(color = MaterialTheme.colorScheme.surfaceContainerHigh.takeIf { panes } ?: MaterialTheme.colorScheme.surfaceContainer, shape = RoundedCornerShape(12.dp), modifier = Modifier.padding(horizontal = 16.dp)) {
                    RecordNotices(recorder.denied, Modifier.padding(start = 16.dp, end = 8.dp, top = 12.dp))
                }
                Spacer(Modifier.size(12.dp))
                AnimatedVisibility(!besideRecording, enter = fadeIn(tween(PANE_FADE_MS)), exit = fadeOut(tween(PANE_FADE_MS))) {
                    RecordButton(recordingNow, onClick = { if (recordingNow) stored = Screen.Record else recorder.start() })
                }
            } else Column(Modifier.align(Alignment.BottomEnd).padding(16.dp).padding(bottom = lift), horizontalAlignment = Alignment.End) {
                Surface(color = MaterialTheme.colorScheme.surfaceContainerHigh, shape = RoundedCornerShape(12.dp)) {
                    RecordNotices(recorder.denied, Modifier.padding(start = 16.dp, end = 8.dp, top = 12.dp))
                }
                Spacer(Modifier.size(12.dp))
                AnimatedVisibility(!besideRecording, enter = fadeIn(tween(PANE_FADE_MS)), exit = fadeOut(tween(PANE_FADE_MS))) {
                    ExtendedFloatingActionButton(
                        onClick = { if (recordingNow) stored = Screen.Record else { view.tick(); recorder.start() } },
                        // TalkBack reads the button by its icon: Material hides the text from it.
                        icon = { Icon(if (recordingNow) Icons.Filled.GraphicEq else Icons.Filled.Mic, stringResource(if (recordingNow) R.string.recording else R.string.start_recording)) },
                        text = { Text(stringResource(if (recordingNow) R.string.recording else R.string.record_action)) },
                        containerColor = PrimaryFill,
                        contentColor = OnPrimaryFill,
                    )
                }
            }
        }
    }
    val settingsPage: @Composable (SettingsPage) -> Unit = { which ->
        when (which) {
            SettingsPage.Ui -> UiSettings(state, vm)
            SettingsPage.Tuning -> TuningSettings(state, vm)
            SettingsPage.Processing -> ProcessingSettings(state, vm)
            SettingsPage.Files -> FilesSettings(
                state, vm,
                onTrash = { trashReturn = Screen.SettingsPage; stored = Screen.Trash },
            )
            SettingsPage.Sync -> SyncSettings(vm)
            SettingsPage.Advanced -> AdvancedSettings(state, vm)
            SettingsPage.Cloud -> CloudSettings(state, vm)
            SettingsPage.Updates -> UpdatesSettings(state, vm)
            SettingsPage.About -> AboutScreen()
            SettingsPage.ReleaseNotes -> ReleaseNotesScreen()
        }
    }
    // What stands above everything but the list: the note's actions, or a title with the way back.
    val topBar: @Composable (Screen) -> Unit = { which ->
        when (which) {
            Screen.Record, Screen.Main -> { }
            // Beside the list there is nothing to go back to.
            Screen.Detail -> {
                val (note, text) = if (detail.selected != null || shown == Screen.Detail) detail to (if (opening != null) detail.transcript else draft ?: state.transcript) else held.value
                NoteTopBar(note, vm, transcript = text, audioMark = drive.audio[note.selected?.fileName]?.letters.orEmpty(), onBack = if (panes) null else { { back() } })
            }
            else -> {
                val categoriesBeside = settingsBeside && which != Screen.Trash
                TopAppBar(
                    title = {
                        Text(
                            when {
                                which == Screen.Trash -> stringResource(R.string.recently_deleted)
                                which == Screen.Settings || categoriesBeside -> stringResource(R.string.settings)
                                else -> SettingsTitle(page)
                            },
                        )
                    },
                    navigationIcon = {
                        if (!categoriesBeside) IconButton(onClick = { back() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
                    },
                    actions = {
                        if (categoriesBeside) {
                            IconButton(onClick = { pageReturn = Screen.Settings; stored = Screen.Main }) { Icon(Icons.Filled.Close, stringResource(R.string.close)) }
                        }
                    },
                )
            }
        }
    }
    val content: @Composable (Screen) -> Unit = { which ->
        when (which) {
            // Only beside the list: no note is open.
            Screen.Main -> Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                if (!listLoading && state.notes.isNotEmpty()) Text(stringResource(R.string.select_note), color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Screen.Record -> RecordScreen()
            Screen.Detail -> NoteDetail(
                if (detail.selected != null || shown == Screen.Detail) detail else held.value.first, vm,
                if (detail.selected == null && shown != Screen.Detail) held.value.second else if (opening != null) detail.transcript else draft ?: state.transcript,
                // Nothing is typed into a note that is not there yet.
                onEdit = { text -> if (opening == null) draft = text.takeUnless { it == state.transcript } },
                audioMark = drive.audio[detail.selected?.fileName]?.letters.orEmpty(),
                onCloudSettings = { page = SettingsPage.Cloud; pageReturn = Screen.Detail; stored = Screen.SettingsPage },
                // Until the list is read the note has only the name the widget gave.
                pendingTitle = opening?.key?.let { if (NoteNaming.isAlreadyNamed(it)) NoteNaming.titleOf(it) else it }.orEmpty(),
                roomy = panes,
            )
            Screen.Settings, Screen.SettingsPage -> when {
                settingsBeside -> Row(Modifier.fillMaxSize()) {
                    SettingsHome(state, vm, { trashReturn = Screen.Settings; stored = Screen.Trash }, Modifier.width(300.dp).fillMaxHeight(), selected = page, onOpen = { page = it; stored = Screen.SettingsPage })
                    VerticalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                    Crossfade(page, Modifier.weight(1f).fillMaxHeight(), animationSpec = tween(PANE_FADE_MS), label = "settings") { settingsPage(it) }
                }
                which == Screen.Settings -> SettingsHome(state, vm, { trashReturn = Screen.Settings; stored = Screen.Trash }, Modifier.fillMaxSize(), onOpen = { page = it; stored = Screen.SettingsPage })
                else -> settingsPage(page)
            }
            Screen.Trash -> TrashScreen(state, vm)
        }
    }

    if (panes) {
        val pane = MaterialTheme.colorScheme.surfaceContainer
        Scaffold(
            snackbarHost = { SnackbarHost(snackbar, Modifier.navigationBarsPadding()) },
            containerColor = pane,
            // Each pane keeps clear of the system bars itself.
            contentWindowInsets = WindowInsets(0, 0, 0, 0),
        ) { padding ->
            Row(Modifier.padding(padding).fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Horizontal))) {
                Scaffold(
                    modifier = Modifier.width(listWidth).fillMaxHeight(),
                    containerColor = pane,
                    topBar = {
                        Column {
                            listBar(listWidth)
                            if (!modern) ProcessingBar(state.status)
                        }
                    },
                ) { inner -> Box(Modifier.padding(inner).fillMaxSize()) { list() } }
                VerticalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                // The right side fades from one thing to the next; from note to note only the text changes.
                Crossfade(shown, Modifier.weight(1f).fillMaxHeight(), animationSpec = tween(PANE_FADE_MS), label = "pane") { which ->
                    Scaffold(
                        topBar = { topBar(which) },
                        bottomBar = { if (which == Screen.Detail) PlayerBar(vm.player, working = state.audioBusy) },
                    ) { inner -> Box(Modifier.padding(inner).fillMaxSize()) { content(which) } }
                }
            }
        }
    } else {
        val phone: @Composable (Screen) -> Unit = { which ->
            Scaffold(
                snackbarHost = { SnackbarHost(snackbar) },
                topBar = {
                    Column {
                        if (which == Screen.Main) listBar(null) else topBar(which)
                        // The modern look says it in the row of the recording and in the open note.
                        if (!modern && (which == Screen.Main || which == Screen.Detail)) ProcessingBar(state.status)
                    }
                },
                bottomBar = { if (which == Screen.Detail) PlayerBar(vm.player, working = state.audioBusy) },
            ) { padding ->
                Box(Modifier.padding(padding).fillMaxSize()) {
                    if (which == Screen.Main) list() else content(which)
                }
            }
        }
        if (!modern) phone(shown)
        else AnimatedContent(
            shown,
            Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface),
            transitionSpec = {
                // Deeper screens come in from the right, going back they leave that way.
                val forward = depth(targetState) >= depth(initialState)
                (slideInHorizontally(tween(SLIDE_MS)) { if (forward) it / 3 else -it / 3 } + fadeIn(tween(SLIDE_MS))) togetherWith
                    (slideOutHorizontally(tween(SLIDE_MS)) { if (forward) -it / 3 else it / 3 } + fadeOut(tween(SLIDE_MS / 2)))
            },
            label = "screen",
        ) { which -> phone(which) }
    }
}

private fun depth(screen: Screen) = when (screen) {
    Screen.Main -> 0
    Screen.Detail, Screen.Record, Screen.Settings -> 1
    Screen.SettingsPage -> 2
    Screen.Trash -> 3
}

private const val SLIDE_MS = 260

/** The window-level settings: dim the screen while recording or playing, stop playback when the app leaves the screen. */
@Composable
private fun ScreenBehaviour(vm: MainViewModel, settings: JotterSettings) {
    val context = LocalContext.current
    val player = vm.player.state.collectAsState()
    val recorder = Recorder.state.collectAsState()
    val busy by remember(player, recorder) { derivedStateOf { player.value.playing || recorder.value.active } }
    val dim = settings.dimScreen && busy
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
    } else if (state.folderFailed) {
        Text(stringResource(R.string.error_folder_read), Modifier.padding(16.dp), color = MaterialTheme.colorScheme.error)
    }
}

/**
 * Back (not beside the list, where [onBack] is null), and what can be done with the open note: transcribe again, star, info,
 * share, delete; in the modern look the star and a menu with the rest. Share asks whether the text, the recording or both go out; without a [transcript] it is the recording right away. Above the three stands the app of the last share ([LastShare]).
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun NoteTopBar(state: UiState, vm: MainViewModel, transcript: String, audioMark: String, onBack: (() -> Unit)?) {
    val context = LocalContext.current
    val note = state.selected
    var deleteOpen by remember { mutableStateOf(false) }
    var infoOpen by remember(state.selectedKey) { mutableStateOf(false) }
    var shareOpen by remember(state.selectedKey) { mutableStateOf(false) }
    // The app of the last share, read each time the menu opens.
    var lastShare by remember { mutableStateOf<ShareTarget?>(null) }
    /** False when no app takes it. */
    fun start(intent: Intent): Boolean = try {
        context.startActivity(intent)
        true
    } catch (_: ActivityNotFoundException) {
        false
    } catch (_: SecurityException) {
        false
    } catch (e: RuntimeException) {
        if (e.cause !is TransactionTooLargeException) throw e
        vm.showShareTooLong()
        true
    }
    /** The bin: a starred note stays, and unless that is switched off there is a question first. */
    fun delete() {
        when {
            note == null -> {}
            note.starred -> vm.showStarredHint()
            state.settings.confirmDelete -> deleteOpen = true
            else -> vm.deleteWithUndo(note.key)
        }
    }
    fun share(kind: ShareKind, to: ComponentName? = null) {
        shareOpen = false
        val send = note?.let { vm.sendIntent(it.key, kind, it.title, transcript) } ?: return
        // Straight to the last app; when it does not take it, the share sheet.
        if (to == null || !start(Intent(send).setComponent(to))) start(LastShare.chooser(context, send, kind))
    }
    val modern = ModernLook
    var menuOpen by remember(state.selectedKey) { mutableStateOf(false) }
    var renameOpen by remember(state.selectedKey) { mutableStateOf(false) }
    val view = LocalView.current
    TopAppBar(
        title = { },
        navigationIcon = {
            if (onBack != null) IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
        },
        actions = {
            if (!modern) {
                // Transcribing again needs the speech model or a usable cloud service: without either it is not offered.
                if (state.canTranscribe(note)) {
                    IconButton(onClick = { vm.retranscribe() }, enabled = note != null && state.status == Status.Idle) {
                        Icon(Icons.Filled.Autorenew, stringResource(R.string.retranscribe))
                    }
                }
                IconButton(onClick = { note?.let { vm.toggleStar(it.key) } }, enabled = note != null) {
                    if (note?.starred == true) Icon(Icons.Filled.Star, stringResource(R.string.star_remove), tint = Secondary)
                    else Icon(Icons.Outlined.StarOutline, stringResource(R.string.star_add))
                }
                IconButton(onClick = { infoOpen = true }, enabled = note != null) { Icon(Icons.Outlined.Info, stringResource(R.string.info)) }
                Box {
                    IconButton(
                        onClick = {
                            if (transcript.isBlank()) share(ShareKind.Audio)
                            else { lastShare = LastShare.load(context); shareOpen = true }
                        },
                        enabled = note != null,
                    ) { Icon(Icons.Filled.Share, stringResource(R.string.share)) }
                    DropdownMenu(expanded = shareOpen, onDismissRequest = { shareOpen = false }) {
                        lastShare?.let { last ->
                            DropdownMenuItem(
                                text = {
                                    Column(Modifier.padding(vertical = 8.dp)) {
                                        Text(stringResource(R.string.share_to, last.label))
                                        Text(stringResource(last.kind.label), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                    }
                                },
                                leadingIcon = { Image(last.icon, null, Modifier.size(24.dp)) },
                                onClick = { share(last.kind, last.component) },
                            )
                            HorizontalDivider()
                        }
                        ShareKind.entries.forEach { kind ->
                            DropdownMenuItem(text = { Text(stringResource(kind.label)) }, onClick = { share(kind) })
                        }
                    }
                }
                IconButton(onClick = { delete() }, enabled = note != null) { Icon(Icons.Filled.Delete, stringResource(R.string.delete)) }
                return@TopAppBar
            }
            IconButton(onClick = { view.tick(); note?.let { vm.toggleStar(it.key) } }, enabled = note != null) {
                if (note?.starred == true) Icon(Icons.Filled.Star, stringResource(R.string.star_remove), tint = Secondary)
                else Icon(Icons.Outlined.StarOutline, stringResource(R.string.star_add))
            }
            IconButton(onClick = { lastShare = LastShare.load(context); shareOpen = false; menuOpen = true }, enabled = note != null) {
                Icon(Icons.Filled.MoreVert, stringResource(R.string.more))
            }
        },
    )
    if (menuOpen && note != null) {
        ModalBottomSheet(onDismissRequest = { menuOpen = false }) {
            @Composable
            fun item(
                label: String, icon: ImageVector, supporting: String? = null, color: Color = Color.Unspecified,
                image: ImageBitmap? = null, onClick: () -> Unit,
            ) = ListItem(
                leadingContent = {
                    // The app a note went to last shows its own icon.
                    if (image != null) Image(image, null, Modifier.size(24.dp))
                    else Icon(icon, null, tint = if (color == Color.Unspecified) MaterialTheme.colorScheme.onSurfaceVariant else color)
                },
                headlineContent = { Text(label, color = color) },
                supportingContent = supporting?.let { { Text(it) } },
                colors = ListItemDefaults.colors(containerColor = Color.Transparent),
                modifier = Modifier.clickable(onClick = onClick),
            )
            if (shareOpen) {
                lastShare?.let { last ->
                    item(stringResource(R.string.share_to, last.label), Icons.Filled.Share, stringResource(last.kind.label), image = last.icon) { menuOpen = false; share(last.kind, last.component) }
                }
                ShareKind.entries.forEach { kind ->
                    val icon = when (kind) {
                        ShareKind.Text -> Icons.Filled.Description
                        ShareKind.Audio -> Icons.Filled.GraphicEq
                        ShareKind.Both -> Icons.Filled.AttachFile
                    }
                    item(stringResource(kind.label), icon) { menuOpen = false; share(kind) }
                }
            } else {
                item(stringResource(R.string.rename), Icons.Filled.Edit) { menuOpen = false; renameOpen = true }
                // Transcribing again needs the speech model or a usable cloud service: without either it is not offered.
                if (state.canTranscribe(note) && state.status == Status.Idle) item(stringResource(R.string.retranscribe), Icons.Filled.Replay) { menuOpen = false; vm.retranscribe() }
                item(stringResource(R.string.share), Icons.Filled.Share) { if (transcript.isBlank()) { menuOpen = false; share(ShareKind.Audio) } else shareOpen = true }
                item(stringResource(R.string.info), Icons.Outlined.Info) { menuOpen = false; infoOpen = true }
                item(stringResource(R.string.delete), Icons.Filled.Delete, color = MaterialTheme.colorScheme.error) {
                    menuOpen = false
                    view.tick()
                    delete()
                }
            }
            Spacer(Modifier.size(16.dp))
        }
    }
    if (renameOpen && note != null) RenameDialog(note.title, onDismiss = { renameOpen = false }) { vm.rename(note.key, it) }
    if (infoOpen && note != null) {
        val file = vm.note(note.key)
        // As the note's status line says it: measured, or else what Drive knows.
        val done = listOfNotNull(
            R.string.audio_declicked.takeIf { state.audio?.declicked ?: ('D' in audioMark) },
            R.string.audio_denoised.takeIf { state.audio?.denoised ?: ('R' in audioMark) },
            R.string.audio_normalized.takeIf { state.audio?.normalized ?: ('N' in audioMark) },
            R.string.audio_trimmed.takeIf { state.audio?.trimmed ?: ('T' in audioMark) },
        )
        if (file != null) NoteInfoDialog(file, note.recordedAt, state.settings.folderUri, done) { infoOpen = false }
    }
    if (deleteOpen && note != null) {
        DeleteDialog(note.title, toTrash = state.settings.trash, onDismiss = { deleteOpen = false }) { dontAskAgain ->
            if (dontAskAgain) vm.updateSettings { it.copy(confirmDelete = false) }
            vm.deleteWithUndo(note.key)
        }
    }
}

/**
 * The audio state of the open note on its own line below the date: what was done (De-clicked, Volume normalized, Trimmed) and,
 * in color, what can still be done (a tap runs it; with "De-click" on in Processing, Normalize and Trim filter the clicks first),
 * plus Restore once Jotter keeps the original; in the modern look as chips.
 *
 * Measuring a new recording takes a moment. The line comes with it in one piece, or before when Drive already says all of it: no
 * entry ever moves another one aside. The title and the transcript below stay too: the room for every entry is kept free from the
 * start, and the line never gets lower while the note is open. The place of the Restore button is always free.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AudioLine(state: UiState, vm: MainViewModel, audioMark: String) {
    val audio = state.audio
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val style = MaterialTheme.typography.bodySmall
    var confirm by remember(state.selectedKey) { mutableStateOf<AudioAction?>(null) }
    var confirmOpen by remember(state.selectedKey) { mutableStateOf(false) }
    // Other formats are not edited: nothing is offered for them.
    val editable = state.selected?.let { AudioEditor.editable(it.fileName) } ?: true
    val measuring = audio == null && editable
    // For each step: the text when it is done or offered (null: neither), and the action to run, or null when it is done.
    @Composable
    fun entry(done: Boolean, doneText: Int, offered: Boolean, offerText: Int, action: AudioAction) =
        if (done) stringResource(doneText) to null else if (offered) stringResource(offerText) to action else null
    @Composable
    fun entries(unsure: Boolean) = listOfNotNull(
        entry(audio?.declicked ?: ('D' in audioMark), R.string.audio_declicked, audio?.offers(AudioAction.Declick) ?: unsure, R.string.audio_declick, AudioAction.Declick),
        entry(audio?.denoised ?: ('R' in audioMark), R.string.audio_denoised, editable, R.string.audio_denoise, AudioAction.Denoise),
        entry(audio?.normalized ?: ('N' in audioMark), R.string.audio_normalized, editable, R.string.audio_normalize, AudioAction.Normalize),
        entry(audio?.trimmed ?: ('T' in audioMark), R.string.audio_trimmed, audio?.offers(AudioAction.Trim) ?: unsure, R.string.audio_trim, AudioAction.Trim),
    )
    // While measuring, the line is only shown when nothing can come between its entries any more: rather empty for a moment than moving.
    val items = if (measuring && !('D' in audioMark && 'T' in audioMark)) emptyList() else entries(unsure = false)
    if (items.isEmpty() && !editable) return
    fun run(action: AudioAction) {
        if (vm.editLosesOriginal()) { confirm = action; confirmOpen = true } else vm.editAudio(action)
    }
    val tallest = remember(state.selectedKey) { Tallest() }
    Box(Modifier.padding(top = if (ModernLook) 6.dp else 2.dp).fillMaxWidth().neverLower(tallest)) {
        if (measuring) {
            // Unseen, only for its height: every entry there could be.
            val all = entries(unsure = true)
            val unseen = Modifier.fillMaxWidth().alpha(0f).clearAndSetSemantics { }
            if (ModernLook) FlowRow(unseen, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                all.forEach { (text, action) ->
                    if (action == null) FilterChip(true, onClick = { }, enabled = false, label = { Text("✓ $text") })
                    else AssistChip(onClick = { }, enabled = false, label = { Text(text) })
                }
                // Something was done: the original may be here, and with it Restore.
                if (audioMark.isNotEmpty()) AssistChip(onClick = { }, enabled = false, label = { Text(stringResource(R.string.audio_restore)) }, leadingIcon = { Spacer(Modifier.size(18.dp)) })
            } else DotLine(all.size, unseen) { i ->
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(all[i].first, Modifier.weight(1f, fill = false), style = style)
                    if (i == all.lastIndex) Spacer(Modifier.size(AUDIO_SLOT))
                }
            }
        }
        if (items.isEmpty()) Unit
        else if (ModernLook) FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            items.forEach { (text, action) ->
                if (action == null) FilterChip(true, onClick = {}, label = { Text("✓ $text") })
                else AssistChip(onClick = { run(action) }, enabled = !state.audioBusy, label = { Text(text) })
            }
            if (state.audioBusy) {
                CircularProgressIndicator(Modifier.size(18.dp).align(Alignment.CenterVertically), strokeWidth = 2.dp, color = Secondary)
            } else if (audio?.canRestore == true) {
                AssistChip(
                    onClick = { vm.editAudio(null) }, label = { Text(stringResource(R.string.audio_restore)) },
                    leadingIcon = { Icon(Icons.Filled.Replay, null, Modifier.size(18.dp)) },
                )
            }
        } else DotLine(items.size, Modifier.fillMaxWidth()) { i ->
            val (text, action) = items[i]
            Row(verticalAlignment = Alignment.CenterVertically) {
                val room = Modifier.weight(1f, fill = false)
                if (action == null) Text(text, room, style = style, color = muted)
                else Text(
                    text, style = style, color = if (state.audioBusy) muted else PrimaryText,
                    modifier = room.clickable(enabled = audio != null && !state.audioBusy) { run(action) },
                )
                // Belongs to the last text, so that it never wraps into a line of its own.
                if (i == items.lastIndex) Box(Modifier.size(AUDIO_SLOT), contentAlignment = Alignment.Center) {
                    if (state.audioBusy) {
                        CircularProgressIndicator(Modifier.size(14.dp), strokeWidth = 2.dp, color = Secondary)
                    } else if (audio?.canRestore == true) {
                        IconButton(onClick = { vm.editAudio(null) }, modifier = Modifier.size(AUDIO_SLOT)) {
                            Icon(Icons.Filled.Replay, stringResource(R.string.audio_restore), Modifier.size(18.dp), tint = muted)
                        }
                    }
                }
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

/**
 * Small entries in a line with a dot between them, wrapping where the room ends. A dot is only drawn between two entries on the
 * same row, so no row begins or ends with one. [entry] emits exactly one element for its index.
 */
@Composable
private fun DotLine(count: Int, modifier: Modifier = Modifier, entry: @Composable (Int) -> Unit) {
    Layout(content = {
        repeat(count) { entry(it) }
        repeat(count - 1) { Text("  ·  ", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
    }, modifier) { measurables, constraints ->
        val parts = measurables.map { it.measure(constraints.copy(minWidth = 0, minHeight = 0)) }
        val entries = parts.take(count)
        val dots = parts.drop(count)
        val rows = mutableListOf<MutableList<Int>>()
        var end = 0
        entries.forEachIndexed { i, part ->
            val next = if (i == 0) part.width else end + dots[i - 1].width + part.width
            if (i == 0 || next > constraints.maxWidth) {
                rows += mutableListOf(i)
                end = part.width
            } else {
                rows.last() += i
                end = next
            }
        }
        val heights = rows.map { row -> row.maxOf { entries[it].height } }
        val widest = rows.maxOfOrNull { row -> row.sumOf { entries[it].width } + row.drop(1).sumOf { dots[it - 1].width } } ?: 0
        layout(constraints.constrainWidth(widest), constraints.constrainHeight(heights.sum())) {
            var y = 0
            rows.forEachIndexed { r, row ->
                var x = 0
                for (i in row) {
                    // A dot that is not placed is not drawn.
                    if (i != row.first()) dots[i - 1].let { it.placeRelative(x, y + (heights[r] - it.height) / 2); x += it.width }
                    entries[i].let { it.placeRelative(x, y + (heights[r] - it.height) / 2); x += it.width }
                }
                y += heights[r]
            }
        }
    }
}

/** The greatest height something had at its present width. */
private class Tallest { var width = -1; var height = 0 }

/** Keeps the greatest height so far, so that what stands below does not move up again. */
private fun Modifier.neverLower(tallest: Tallest) = layout { measurable, constraints ->
    val it = measurable.measure(constraints)
    if (tallest.width != it.width) { tallest.width = it.width; tallest.height = 0 }
    tallest.height = maxOf(tallest.height, it.height)
    layout(it.width, tallest.height) { it.placeRelative(0, 0) }
}

/** The place kept free at the end of the audio line for Restore or the progress circle. */
private val AUDIO_SLOT = 28.dp

/** Why the open note has only a plain title although [provider] should write it; a tap leads to where that is set up. */
@Composable
private fun TitleHint(note: NoteItem?, provider: ApiProvider, onCloudSettings: () -> Unit) {
    val owed = note?.owedTitle ?: return
    val passes = owed.why == OwedTitle.Why.Away
    Text(
        owedTitleText(owed, provider),
        Modifier.fillMaxWidth().then(if (passes) Modifier else Modifier.clickable(onClick = onCloudSettings)).padding(bottom = 12.dp),
        style = MaterialTheme.typography.bodySmall,
        color = if (passes) MaterialTheme.colorScheme.onSurfaceVariant else MaterialTheme.colorScheme.error,
        maxLines = 6, overflow = TextOverflow.Ellipsis,
    )
}

/** One note: when it was recorded, its title (a tap renames it) and the transcript, which can be edited in place. */
@Composable
private fun NoteDetail(
    state: UiState, vm: MainViewModel, text: String, onEdit: (String) -> Unit,
    audioMark: String, onCloudSettings: () -> Unit,
    /** Shown as the title while the note itself is not known yet. */
    pendingTitle: String = "",
    /** Beside the list on a tablet: wider margins, and lines that do not run across the whole screen. */
    roomy: Boolean = false,
) {
    val note = state.selected
    val modern = ModernLook
    var renameOpen by remember { mutableStateOf(false) }
    val locale = LocalConfiguration.current.locales[0]
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val meta = remember(note?.recordedAt, note?.durationMs, locale) {
        if (note == null) listOf("") else listOfNotNull(   // the empty line keeps its height
            DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
                .format(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault())),
            note.durationMs?.let { formatDuration(it) },
        )
    }
    val renameLabel = stringResource(R.string.rename)
    val transcriptLabel = stringResource(R.string.transcript)
    val transcriptStyle = TextStyle(fontFamily = Serif, fontSize = 18.sp, lineHeight = 28.sp, color = MaterialTheme.colorScheme.onSurface)

    Column(Modifier.fillMaxSize().padding(horizontal = if (roomy) 32.dp else 20.dp)) {
        val title = @Composable { room: Modifier ->
            Text(
                note?.title ?: pendingTitle,
                room.fillMaxWidth().clickable(enabled = note != null, onClickLabel = renameLabel) { renameOpen = true },
                style = MaterialTheme.typography.headlineSmall,
            )
        }
        if (modern) {
            title(Modifier)
            DotLine(meta.size, Modifier.padding(top = 4.dp)) { Text(meta[it], style = MaterialTheme.typography.bodySmall, color = muted) }
            AudioLine(state, vm, audioMark)
            Spacer(Modifier.size(12.dp))
            TitleHint(note, state.settings.textProvider, onCloudSettings)
        } else {
            DotLine(meta.size) { Text(meta[it], style = MaterialTheme.typography.bodySmall, color = muted) }
            AudioLine(state, vm, audioMark)
            title(Modifier.padding(top = 6.dp))
            Box(Modifier.padding(top = 14.dp, bottom = 14.dp).size(width = 40.dp, height = 2.dp).background(Secondary))
            TitleHint(note, state.settings.textProvider, onCloudSettings)
        }
        if (note?.noGeminiCredit == true) GeminiCreditCard(onCloudSettings)
        else note?.error?.let { error ->
            if (!modern) Text(error, Modifier.padding(bottom = 8.dp), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
            else Surface(Modifier.fillMaxWidth().padding(bottom = 12.dp), shape = RoundedCornerShape(20.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
                Row(Modifier.padding(start = 16.dp, end = 8.dp, top = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(stringResource(R.string.transcription_failed), color = MaterialTheme.colorScheme.error)
                        Text(error, style = MaterialTheme.typography.bodySmall, color = muted, maxLines = 3, overflow = TextOverflow.Ellipsis)
                    }
                    if (state.canTranscribe(note)) TextButton(onClick = { vm.retranscribe() }, enabled = state.status == Status.Idle) { Text(stringResource(R.string.try_again)) }
                }
            }
        }
        if (modern && note != null && note.key == state.processingKey) Row(Modifier.padding(bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp, color = Secondary)
            Spacer(Modifier.size(10.dp))
            Text(stringResource(R.string.transcribing), color = muted)
        }
        // Why this note has no transcript yet, as a card that leads to where it is fixed.
        val keyProblem = when {
            note == null || note.named || state.settings.cloud.way == SpeechWay.None || state.canTranscribe(note) -> null
            !state.settings.cloud.goesOnline(note.durationMs) -> stringResource(R.string.speech_model_needed)
            state.settings.provider == ApiProvider.CUSTOM -> null
            !state.hasKey -> stringResource(R.string.key_missing, state.settings.provider.displayName)
            state.keyState == KeyState.Rejected -> stringResource(R.string.key_rejected, state.settings.provider.displayName)
            else -> null
        }
        if (keyProblem != null) {
            Surface(
                onClick = onCloudSettings,
                modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp),
                shape = RoundedCornerShape(12.dp),
                color = Primary.copy(alpha = 0.12f),
                border = BorderStroke(1.dp, Primary.copy(alpha = 0.55f)),
            ) {
                Row(Modifier.padding(start = 14.dp, end = 8.dp, top = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.Key, null, Modifier.size(20.dp), tint = Primary)
                    Spacer(Modifier.size(12.dp))
                    Text(keyProblem, Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
                    Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, stringResource(R.string.settings_cloud), tint = Primary)
                }
            }
        }
        // The passage that is heard right now, while this note plays (or stands somewhere inside).
        val context = LocalContext.current
        val playback = vm.player.state.collectAsState()
        val length = note?.durationMs ?: 0L
        val heard by remember(note?.key, text, length) {
            // Reads a file and lines up all words: only once it plays, not for every letter that is typed.
            val follower by lazy(LazyThreadSafetyMode.NONE) { TextFollow(text, Timings.read(context, text, length), length) }
            derivedStateOf {
                val now = playback.value
                if (note != null && now.key == note.key && (now.playing || now.positionMs in 1 until now.durationMs)) follower.at(now.positionMs) else null
            }
        }
        // The finished transcript opens where its draft was being read.
        val place = remember(state.opened) { ScrollState(0) }
        val page = Modifier.widthIn(max = if (roomy) 760.dp else Dp.Unspecified).fillMaxWidth().weight(1f)
        // While the speech model writes, its text so far stands in the place of the transcript; text that was typed is never covered.
        if (state.heard.isNotEmpty() && text == state.transcript) {
            Box(page) {   // its own: SelectionContainer does not hand the weight on
                SelectionContainer { Text(state.heard, Modifier.fillMaxSize().verticalScroll(place), style = transcriptStyle, color = muted) }
            }
            Text(stringResource(R.string.transcript_draft), Modifier.padding(vertical = 8.dp), style = MaterialTheme.typography.bodySmall, color = SecondaryText)
        } else TranscriptField(
            text, onEdit, note = state.opened, scroll = place, style = transcriptStyle, label = transcriptLabel, modifier = page, follow = heard,
        )
        if (text != state.transcript) {
            Button(onClick = { vm.saveTranscript(text) }, Modifier.align(Alignment.End).padding(vertical = 8.dp)) { Text(stringResource(R.string.save)) }
        }
    }

    val key = state.selectedKey ?: return
    if (renameOpen) RenameDialog(note?.title.orEmpty(), onDismiss = { renameOpen = false }) { vm.rename(key, it) }
}
