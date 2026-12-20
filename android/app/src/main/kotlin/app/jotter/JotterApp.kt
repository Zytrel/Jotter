package app.jotter

import android.app.Activity
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.compose.runtime.DisposableEffect
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.jotter.audio.Recorder
import app.jotter.data.JotterSettings
import app.jotter.ui.AdvancedSettings
import app.jotter.ui.CloudSettings
import app.jotter.ui.FilesSettings
import app.jotter.ui.SettingsHome
import app.jotter.ui.SettingsPage
import app.jotter.ui.SettingsTitle
import app.jotter.ui.TrashScreen
import app.jotter.ui.TuningSettings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.PrimaryTabRow
import androidx.compose.material3.Tab
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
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
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import app.jotter.core.ApiProvider
import app.jotter.ui.DeleteDialog
import app.jotter.ui.ListenTab
import app.jotter.ui.CloudButton
import app.jotter.ui.CloudIndicator
import app.jotter.ui.RefreshButton
import app.jotter.ui.ListenTopBar
import app.jotter.ui.PlayerBar
import app.jotter.ui.RecordTab
import app.jotter.ui.RenameDialog
import app.jotter.ui.SortOrder
import app.jotter.core.BackupPrune
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.ui.text.input.KeyboardType

private enum class Screen { Main, Detail, Settings, SettingsPage, Trash }
private enum class MainTab { Record, Listen }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun JotterApp(vm: MainViewModel) {
    val state by vm.state.collectAsState()
    val drive by vm.drive.state.collectAsState()
    val online by vm.online.collectAsState()
    val refreshing by vm.refreshing.collectAsState()
    var screen by rememberSaveable { mutableStateOf(Screen.Main) }
    var page by rememberSaveable { mutableStateOf(SettingsPage.Tuning) }
    // Where "back" goes from the Recently deleted screen.
    var trashReturn by rememberSaveable { mutableStateOf(Screen.Main) }
    var tab by rememberSaveable { mutableStateOf(MainTab.Record) }
    var query by rememberSaveable { mutableStateOf<String?>(null) }
    var sort by rememberSaveable { mutableStateOf(SortOrder.Newest) }
    val snackbar = remember { SnackbarHostState() }

    LaunchedEffect(state.message) {
        state.message?.let { snackbar.showSnackbar(it); vm.consumeMessage() }
    }
    // A deleted note clears the selection: leave the detail screen.
    LaunchedEffect(state.selectedKey) { if (state.selectedKey == null && screen == Screen.Detail) screen = Screen.Main }

    ScreenBehaviour(vm, state.settings)

    fun back() {
        when (screen) {
            Screen.Detail -> { vm.select(null); screen = Screen.Main }
            Screen.SettingsPage -> screen = Screen.Settings
            Screen.Trash -> screen = trashReturn
            else -> screen = Screen.Main
        }
    }
    BackHandler(enabled = screen != Screen.Main) { back() }
    BackHandler(enabled = screen == Screen.Main && tab == MainTab.Listen && query != null) { query = null }

    Scaffold(
        snackbarHost = { SnackbarHost(snackbar) },
        topBar = {
            Column {
                when {
                    screen != Screen.Main -> TopAppBar(
                        title = {
                            Text(
                                when (screen) {
                                    Screen.Settings -> stringResource(R.string.settings)
                                    Screen.SettingsPage -> SettingsTitle(page)
                                    Screen.Trash -> stringResource(R.string.recently_deleted)
                                    else -> stringResource(R.string.open_transcript)
                                },
                            )
                        },
                        navigationIcon = {
                            IconButton(onClick = { back() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
                        },
                    )
                    tab == MainTab.Record -> TopAppBar(
                        title = { Text(stringResource(R.string.new_recording)) },
                        actions = {
                            CloudIndicator.of(drive, online)?.let { CloudButton(it, onClick = { page = SettingsPage.Files; screen = Screen.SettingsPage }) }
                            RefreshButton(refreshing, onClick = { vm.refreshNowAsync() })
                            IconButton(onClick = { screen = Screen.Settings }) { Icon(Icons.Filled.Settings, stringResource(R.string.settings)) }
                        },
                    )
                    else -> ListenTopBar(
                        count = state.notes.size,
                        query = query,
                        onQuery = { query = it },
                        sort = sort,
                        onSort = { sort = it },
                        cloud = CloudIndicator.of(drive, online),
                        refreshing = refreshing,
                        onRefresh = { vm.refreshNowAsync() },
                        onCloud = { page = SettingsPage.Files; screen = Screen.SettingsPage },
                        onProcess = { vm.refresh(process = true) },
                        onTrash = { trashReturn = Screen.Main; screen = Screen.Trash },
                        onSettings = { screen = Screen.Settings },
                    )
                }
                if (screen == Screen.Main) {
                    PrimaryTabRow(selectedTabIndex = tab.ordinal) {
                        MainTab.entries.forEach { t ->
                            Tab(
                                selected = tab == t,
                                onClick = { tab = t },
                                text = { Text(stringResource(if (t == MainTab.Record) R.string.tab_record else R.string.tab_listen)) },
                                unselectedContentColor = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                    ProcessingBar(state.status)
                }
            }
        },
        bottomBar = {
            if (screen == Screen.Detail || (screen == Screen.Main && tab == MainTab.Listen)) {
                PlayerBar(
                    vm.player,
                    onTranscript = if (screen == Screen.Main) { key -> vm.select(key); screen = Screen.Detail } else null,
                )
            }
        },
    ) { padding ->
        Box(Modifier.padding(padding).fillMaxSize()) {
            when (screen) {
                Screen.Main -> Column(Modifier.fillMaxSize()) {
                    FolderHints(state, onSettings = { page = SettingsPage.Files; screen = Screen.SettingsPage })
                    if (tab == MainTab.Record) RecordTab(vm.player, state.settings)
                    else ListenTab(state, vm, query.orEmpty(), sort, onOpen = { vm.select(it); screen = Screen.Detail })
                }
                Screen.Detail -> NoteDetail(state, vm)
                Screen.Settings -> SettingsHome(onOpen = { page = it; screen = Screen.SettingsPage })
                Screen.SettingsPage -> when (page) {
                    SettingsPage.Tuning -> TuningSettings(state, vm)
                    SettingsPage.Files -> FilesSettings(
                        state, vm,
                        onTrash = { trashReturn = Screen.SettingsPage; screen = Screen.Trash },
                    )
                    SettingsPage.Advanced -> AdvancedSettings(state, vm)
                    SettingsPage.Cloud -> CloudSettings(state, vm)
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

@Composable
private fun NoteDetail(state: UiState, vm: MainViewModel) {
    val note = state.selected
    var renameOpen by remember { mutableStateOf(false) }
    var deleteOpen by remember { mutableStateOf(false) }
    var text by remember(state.selectedKey, state.transcript) { mutableStateOf(state.transcript) }

    Column(Modifier.fillMaxSize().padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(note?.title.orEmpty(), style = MaterialTheme.typography.titleLarge)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = { renameOpen = true }) { Icon(Icons.Filled.Edit, null); Text(stringResource(R.string.rename)) }
            OutlinedButton(onClick = { deleteOpen = true }) { Icon(Icons.Filled.Delete, null); Text(stringResource(R.string.delete)) }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            TextButton(onClick = { vm.retranscribe() }, enabled = state.status == Status.Idle) { Text(stringResource(R.string.retranscribe)) }
            if (state.status is Status.Working) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
        }
        note?.error?.let { Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
        if (note != null && !note.named && !state.hasKey && state.settings.provider != ApiProvider.CUSTOM) {
            Text(stringResource(R.string.key_missing, state.settings.provider.displayName), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        OutlinedTextField(
            value = text,
            onValueChange = { text = it },
            label = { Text(stringResource(R.string.transcript)) },
            modifier = Modifier.fillMaxWidth().weight(1f),
        )
        Button(onClick = { vm.saveTranscript(text) }, enabled = text != state.transcript) { Text(stringResource(R.string.save)) }
    }

    val key = state.selectedKey ?: return
    if (renameOpen) RenameDialog(note?.title.orEmpty(), onDismiss = { renameOpen = false }) { vm.rename(key, it) }
    if (deleteOpen) DeleteDialog(note?.title.orEmpty(), toTrash = state.settings.trash, onDismiss = { deleteOpen = false }) { vm.delete(key) }
}

