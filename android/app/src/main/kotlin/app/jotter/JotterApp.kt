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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.background
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.AlertDialog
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
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.jotter.core.ApiProvider

private enum class Screen { List, Detail, Settings }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun JotterApp(vm: MainViewModel) {
    val state by vm.state.collectAsState()
    var screen by remember { mutableStateOf(Screen.List) }
    val snackbar = remember { SnackbarHostState() }

    LaunchedEffect(state.message) {
        state.message?.let { snackbar.showSnackbar(it); vm.consumeMessage() }
    }
    // A deleted or renamed note clears the selection: leave the detail screen.
    LaunchedEffect(state.selectedKey) { if (state.selectedKey == null && screen == Screen.Detail) screen = Screen.List }

    BackHandler(enabled = screen != Screen.List) {
        if (screen == Screen.Detail) vm.select(null)
        screen = Screen.List
    }

    Scaffold(
        snackbarHost = { SnackbarHost(snackbar) },
        topBar = {
            TopAppBar(
                title = { Text(stringResource(R.string.app_name)) },
                navigationIcon = {
                    if (screen != Screen.List) IconButton(onClick = {
                        if (screen == Screen.Detail) vm.select(null)
                        screen = Screen.List
                    }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
                },
                actions = {
                    if (screen == Screen.List) {
                        IconButton(onClick = { vm.refresh(process = true) }) { Icon(Icons.Filled.Refresh, stringResource(R.string.process_now)) }
                        IconButton(onClick = { screen = Screen.Settings }) { Icon(Icons.Filled.Settings, stringResource(R.string.settings)) }
                    }
                },
            )
        },
    ) { padding ->
        Box(Modifier.padding(padding).fillMaxSize()) {
            when (screen) {
                Screen.List -> NoteList(state, onOpen = { vm.select(it); screen = Screen.Detail }, onSettings = { screen = Screen.Settings })
                Screen.Detail -> NoteDetail(state, vm)
                Screen.Settings -> SettingsScreen(state, vm)
            }
        }
    }
}

@Composable
private fun NoteList(state: UiState, onOpen: (String) -> Unit, onSettings: () -> Unit) {
    Column(Modifier.fillMaxSize()) {
        when (val s = state.status) {
            is Status.Working -> Row(Modifier.fillMaxWidth().padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
                CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
                Spacer(Modifier.size(12.dp))
                Text(stringResource(R.string.processing, s.done + 1, s.total))
            }
            Status.Idle -> {}
        }
        if (!state.settings.folderSet || state.folderLost) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(stringResource(if (state.folderLost) R.string.folder_lost else R.string.no_folder))
                Button(onClick = onSettings) { Text(stringResource(R.string.choose_folder)) }
            }
            return
        }
        if (!state.hasKey && state.settings.provider != ApiProvider.CUSTOM) {
            Text(
                stringResource(R.string.key_missing, state.settings.provider.displayName),
                Modifier.fillMaxWidth().clickable { onSettings() }.padding(16.dp),
                color = MaterialTheme.colorScheme.error,
            )
        }
        if (state.notes.isEmpty()) {
            Text(stringResource(R.string.no_notes), Modifier.padding(16.dp))
            return
        }
        LazyColumn(Modifier.fillMaxSize()) {
            items(state.notes, key = { it.key }) { n ->
                Row(
                    Modifier.fillMaxWidth().clickable { onOpen(n.key) }.padding(horizontal = 16.dp, vertical = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Box(Modifier.size(10.dp).background(if (n.unread) MaterialTheme.colorScheme.primary else androidx.compose.ui.graphics.Color.Transparent, CircleShape))
                    Spacer(Modifier.size(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text(n.title, maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyLarge)
                        if (!n.named) Text(stringResource(R.string.not_processed), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.outline)
                        n.error?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error, maxLines = 3, overflow = TextOverflow.Ellipsis) }
                    }
                }
                HorizontalDivider()
            }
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
            OutlinedButton(onClick = { vm.togglePlayback() }) {
                Icon(if (state.playing) Icons.Filled.Stop else Icons.Filled.PlayArrow, null)
                Text(stringResource(if (state.playing) R.string.stop else R.string.play))
            }
            OutlinedButton(onClick = { renameOpen = true }) { Icon(Icons.Filled.Edit, null); Text(stringResource(R.string.rename)) }
            OutlinedButton(onClick = { deleteOpen = true }) { Icon(Icons.Filled.Delete, null); Text(stringResource(R.string.delete)) }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            TextButton(onClick = { vm.retranscribe() }, enabled = state.status == Status.Idle) { Text(stringResource(R.string.retranscribe)) }
            if (state.status is Status.Working) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
        }
        note?.error?.let { Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
        OutlinedTextField(
            value = text,
            onValueChange = { text = it },
            label = { Text(stringResource(R.string.transcript)) },
            modifier = Modifier.fillMaxWidth().weight(1f),
        )
        Button(onClick = { vm.saveTranscript(text) }, enabled = text != state.transcript) { Text(stringResource(R.string.save)) }
    }

    if (renameOpen) {
        var title by remember { mutableStateOf(note?.title.orEmpty()) }
        AlertDialog(
            onDismissRequest = { renameOpen = false },
            title = { Text(stringResource(R.string.rename)) },
            text = { OutlinedTextField(title, { title = it }, label = { Text(stringResource(R.string.new_title)) }, singleLine = true) },
            confirmButton = { TextButton(onClick = { renameOpen = false; vm.rename(title) }, enabled = title.isNotBlank()) { Text(stringResource(R.string.ok)) } },
            dismissButton = { TextButton(onClick = { renameOpen = false }) { Text(stringResource(R.string.cancel)) } },
        )
    }
    if (deleteOpen) {
        AlertDialog(
            onDismissRequest = { deleteOpen = false },
            title = { Text(stringResource(R.string.delete)) },
            text = { Text(stringResource(R.string.delete_confirm, note?.title.orEmpty())) },
            confirmButton = { TextButton(onClick = { deleteOpen = false; vm.delete() }) { Text(stringResource(R.string.delete)) } },
            dismissButton = { TextButton(onClick = { deleteOpen = false }) { Text(stringResource(R.string.cancel)) } },
        )
    }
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
    }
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
