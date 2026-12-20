package app.jotter

import androidx.activity.compose.BackHandler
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
import app.jotter.ui.ListenTopBar
import app.jotter.ui.PlayerBar
import app.jotter.ui.RecordTab
import app.jotter.ui.RenameDialog
import app.jotter.ui.SortOrder
import app.jotter.core.BackupPrune
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.ui.text.input.KeyboardType

private enum class Screen { Main, Detail, Settings }
private enum class MainTab { Record, Listen }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun JotterApp(vm: MainViewModel) {
    val state by vm.state.collectAsState()
    var screen by rememberSaveable { mutableStateOf(Screen.Main) }
    var tab by rememberSaveable { mutableStateOf(MainTab.Record) }
    var query by rememberSaveable { mutableStateOf<String?>(null) }
    var sort by rememberSaveable { mutableStateOf(SortOrder.Newest) }
    val snackbar = remember { SnackbarHostState() }

    LaunchedEffect(state.message) {
        state.message?.let { snackbar.showSnackbar(it); vm.consumeMessage() }
    }
    // A deleted note clears the selection: leave the detail screen.
    LaunchedEffect(state.selectedKey) { if (state.selectedKey == null && screen == Screen.Detail) screen = Screen.Main }

    fun back() {
        if (screen == Screen.Detail) vm.select(null)
        screen = Screen.Main
    }
    BackHandler(enabled = screen != Screen.Main) { back() }
    BackHandler(enabled = screen == Screen.Main && tab == MainTab.Listen && query != null) { query = null }

    Scaffold(
        snackbarHost = { SnackbarHost(snackbar) },
        topBar = {
            Column {
                when {
                    screen != Screen.Main -> TopAppBar(
                        title = { Text(stringResource(if (screen == Screen.Settings) R.string.settings else R.string.open_transcript)) },
                        navigationIcon = {
                            IconButton(onClick = { back() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
                        },
                    )
                    tab == MainTab.Record -> TopAppBar(
                        title = { Text(stringResource(R.string.new_recording)) },
                        actions = {
                            IconButton(onClick = { screen = Screen.Settings }) { Icon(Icons.Filled.Settings, stringResource(R.string.settings)) }
                        },
                    )
                    else -> ListenTopBar(
                        count = state.notes.size,
                        query = query,
                        onQuery = { query = it },
                        sort = sort,
                        onSort = { sort = it },
                        onProcess = { vm.refresh(process = true) },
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
                    FolderHints(state, onSettings = { screen = Screen.Settings })
                    if (tab == MainTab.Record) RecordTab(vm.player)
                    else ListenTab(state, vm, query.orEmpty(), sort, onOpen = { vm.select(it); screen = Screen.Detail })
                }
                Screen.Detail -> NoteDetail(state, vm)
                Screen.Settings -> SettingsScreen(state, vm)
            }
        }
    }
}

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
    if (deleteOpen) DeleteDialog(note?.title.orEmpty(), onDismiss = { deleteOpen = false }) { vm.delete(key) }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SettingsScreen(state: UiState, vm: MainViewModel) {
    val s = state.settings
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri -> if (uri != null) vm.chooseFolder(uri) }
    var key by remember(s.provider) { mutableStateOf("") }
    var providerOpen by remember { mutableStateOf(false) }
    var langOpen by remember { mutableStateOf(false) }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(stringResource(R.string.folder), style = MaterialTheme.typography.titleMedium)
        Text(if (s.folderSet) android.net.Uri.decode(s.folderUri).substringAfterLast(':') else stringResource(R.string.folder_not_set))
        OutlinedButton(onClick = { picker.launch(null) }) { Text(stringResource(R.string.choose_folder)) }

        HorizontalDivider()
        Text(stringResource(R.string.cloud), style = MaterialTheme.typography.titleMedium)
        Text(stringResource(R.string.cloud_note), style = MaterialTheme.typography.bodySmall)
        ExposedDropdownMenuBox(expanded = providerOpen, onExpandedChange = { providerOpen = it }) {
            OutlinedTextField(
                value = s.provider.displayName, onValueChange = {}, readOnly = true, label = { Text(stringResource(R.string.provider)) },
                trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(providerOpen) },
                modifier = Modifier.menuAnchor().fillMaxWidth(),
            )
            ExposedDropdownMenu(expanded = providerOpen, onDismissRequest = { providerOpen = false }) {
                ApiProvider.entries.forEach { p ->
                    DropdownMenuItem(text = { Text(p.displayName) }, onClick = { providerOpen = false; vm.updateSettings { it.copy(provider = p) } })
                }
            }
        }
        if (s.provider == ApiProvider.CUSTOM) {
            OutlinedTextField(s.customUrl, { v -> vm.updateSettings { it.copy(customUrl = v) } }, label = { Text(stringResource(R.string.endpoint)) }, singleLine = true, modifier = Modifier.fillMaxWidth())
        }
        OutlinedTextField(
            value = key, onValueChange = { key = it }, singleLine = true, visualTransformation = PasswordVisualTransformation(),
            label = { Text(stringResource(R.string.api_key)) },
            placeholder = { if (state.hasKey) Text(stringResource(R.string.key_saved)) },
            supportingText = { if (!state.hasKey && s.provider != ApiProvider.CUSTOM) Text(stringResource(R.string.key_missing, s.provider.displayName)) },
            modifier = Modifier.fillMaxWidth(),
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = { vm.saveKey(s.provider, key); key = "" }, enabled = key.isNotBlank()) { Text(stringResource(R.string.save_key)) }
            if (state.hasKey) OutlinedButton(onClick = { vm.saveKey(s.provider, "") }) { Text(stringResource(R.string.remove_key)) }
        }
        OutlinedTextField(s.transcribeModel, { v -> vm.updateSettings { it.copy(transcribeModel = v.trim()) } }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            label = { Text(stringResource(R.string.transcribe_model)) }, placeholder = { Text(s.provider.transcribeModel) })
        OutlinedTextField(s.textModel, { v -> vm.updateSettings { it.copy(textModel = v.trim()) } }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            label = { Text(stringResource(R.string.text_model)) }, placeholder = { Text(s.provider.textModel) })
        ExposedDropdownMenuBox(expanded = langOpen, onExpandedChange = { langOpen = it }) {
            OutlinedTextField(
                value = languageName(s.language), onValueChange = {}, readOnly = true, label = { Text(stringResource(R.string.speech_language)) },
                trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(langOpen) }, modifier = Modifier.menuAnchor().fillMaxWidth(),
            )
            ExposedDropdownMenu(expanded = langOpen, onDismissRequest = { langOpen = false }) {
                listOf("auto", "en", "de").forEach { code ->
                    DropdownMenuItem(text = { Text(languageName(code)) }, onClick = { langOpen = false; vm.updateSettings { it.copy(language = code) } })
                }
            }
        }

        HorizontalDivider()
        SwitchRow(stringResource(R.string.ai_titles), s.aiTitles) { v -> vm.updateSettings { it.copy(aiTitles = v) } }
        SwitchRow(stringResource(R.string.backup_originals), s.backupOriginals) { v -> vm.updateSettings { it.copy(backupOriginals = v) } }
        Text(stringResource(R.string.backup_note), style = MaterialTheme.typography.bodySmall)
        SwitchRow(stringResource(R.string.prune_backups), s.backupPrune) { v -> vm.updateSettings { it.copy(backupPrune = v) } }
        if (s.backupPrune) {
            var unitOpen by remember { mutableStateOf(false) }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    s.backupPruneValue.toString(),
                    { v -> v.filter { it.isDigit() }.take(4).toIntOrNull()?.takeIf { it >= 1 }?.let { n -> vm.updateSettings { it.copy(backupPruneValue = n) } } },
                    singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.width(96.dp),
                )
                ExposedDropdownMenuBox(expanded = unitOpen, onExpandedChange = { unitOpen = it }, modifier = Modifier.weight(1f)) {
                    OutlinedTextField(
                        value = unitName(s.backupPruneUnit), onValueChange = {}, readOnly = true,
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(unitOpen) }, modifier = Modifier.menuAnchor().fillMaxWidth(),
                    )
                    ExposedDropdownMenu(expanded = unitOpen, onDismissRequest = { unitOpen = false }) {
                        BackupPrune.UNITS.forEach { u ->
                            DropdownMenuItem(text = { Text(unitName(u)) }, onClick = { unitOpen = false; vm.updateSettings { it.copy(backupPruneUnit = u) } })
                        }
                    }
                }
            }
            Text(stringResource(R.string.prune_note), style = MaterialTheme.typography.bodySmall)
        }

        HorizontalDivider()
        app.jotter.ui.DriveSection(vm)
    }
}

@Composable
private fun unitName(u: String) = when (u) {
    "weeks" -> stringResource(R.string.unit_weeks)
    "months" -> stringResource(R.string.unit_months)
    else -> stringResource(R.string.unit_days)
}

@Composable
private fun languageName(code: String) = when (code) {
    "en" -> stringResource(R.string.lang_en)
    "de" -> stringResource(R.string.lang_de)
    else -> stringResource(R.string.lang_auto)
}

@Composable
private fun SwitchRow(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, Modifier.weight(1f))
        Switch(checked, onChange)
    }
}
