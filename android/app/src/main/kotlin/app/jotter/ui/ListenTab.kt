package app.jotter.ui

import android.text.format.Formatter
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Sort
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextField
import androidx.compose.material3.TextFieldDefaults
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
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.jotter.MainViewModel
import app.jotter.NoteItem
import app.jotter.R
import app.jotter.UiState
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

enum class SortOrder(val label: Int, val comparator: Comparator<NoteItem>) {
    Newest(R.string.sort_newest, compareByDescending { it.recordedAt }),
    Oldest(R.string.sort_oldest, compareBy { it.recordedAt }),
    Name(R.string.sort_name, compareBy(String.CASE_INSENSITIVE_ORDER) { it.title }),
    Duration(R.string.sort_duration, compareByDescending { it.durationMs ?: 0L }),
    Size(R.string.sort_size, compareByDescending { it.size ?: 0L }),
}

/** Number of recordings with search and sorting; [query] is null while the search field is closed. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ListenTopBar(
    count: Int,
    query: String?,
    onQuery: (String?) -> Unit,
    sort: SortOrder,
    onSort: (SortOrder) -> Unit,
    onProcess: () -> Unit,
    onSettings: () -> Unit,
) {
    var sortOpen by remember { mutableStateOf(false) }
    var moreOpen by remember { mutableStateOf(false) }
    val focus = remember { FocusRequester() }

    TopAppBar(
        title = {
            if (query == null) {
                Text(pluralStringResource(R.plurals.recordings, count, count))
            } else {
                LaunchedEffect(Unit) { focus.requestFocus() }
                TextField(
                    value = query,
                    onValueChange = onQuery,
                    modifier = Modifier.fillMaxWidth().focusRequester(focus),
                    placeholder = { Text(stringResource(R.string.search)) },
                    singleLine = true,
                    colors = TextFieldDefaults.colors(focusedContainerColor = Color.Transparent, unfocusedContainerColor = Color.Transparent),
                )
            }
        },
        actions = {
            IconButton(onClick = { onQuery(if (query == null) "" else null) }) {
                if (query == null) Icon(Icons.Filled.Search, stringResource(R.string.search))
                else Icon(Icons.Filled.Close, stringResource(R.string.close_search))
            }
            Box {
                IconButton(onClick = { sortOpen = true }) { Icon(Icons.AutoMirrored.Filled.Sort, stringResource(R.string.sort)) }
                DropdownMenu(expanded = sortOpen, onDismissRequest = { sortOpen = false }) {
                    SortOrder.entries.forEach { order ->
                        DropdownMenuItem(
                            text = { Text(stringResource(order.label)) },
                            trailingIcon = { if (order == sort) Icon(Icons.Filled.Check, null) },
                            onClick = { sortOpen = false; onSort(order) },
                        )
                    }
                }
            }
            Box {
                IconButton(onClick = { moreOpen = true }) { Icon(Icons.Filled.MoreVert, stringResource(R.string.more)) }
                DropdownMenu(expanded = moreOpen, onDismissRequest = { moreOpen = false }) {
                    DropdownMenuItem(text = { Text(stringResource(R.string.process_now)) }, onClick = { moreOpen = false; onProcess() })
                    DropdownMenuItem(text = { Text(stringResource(R.string.settings)) }, onClick = { moreOpen = false; onSettings() })
                }
            }
        },
    )
}

@Composable
fun ListenTab(state: UiState, vm: MainViewModel, query: String, sort: SortOrder, onOpen: (String) -> Unit) {
    if (!state.settings.folderSet || state.folderLost) return
    val playing by vm.player.state.collectAsState()
    var renaming by remember { mutableStateOf<NoteItem?>(null) }
    var deleting by remember { mutableStateOf<NoteItem?>(null) }
    val notes = remember(state.notes, query, sort) {
        val q = query.trim()
        state.notes.filter { it.title.contains(q, true) || it.fileName.contains(q, true) }.sortedWith(sort.comparator)
    }

    if (notes.isEmpty()) {
        Text(stringResource(if (state.notes.isEmpty()) R.string.no_notes else R.string.no_matches), Modifier.padding(16.dp))
    }
    LazyColumn(Modifier.fillMaxSize()) {
        items(notes, key = { it.key }) { note ->
            NoteRow(
                note,
                loaded = playing.key == note.key,
                onPlay = { vm.play(note.key) },
                onOpen = { onOpen(note.key) },
                onRename = { renaming = note },
                onDelete = { deleting = note },
            )
            HorizontalDivider()
        }
    }

    renaming?.let { note -> RenameDialog(note.title, onDismiss = { renaming = null }) { vm.rename(note.key, it) } }
    deleting?.let { note -> DeleteDialog(note.title, onDismiss = { deleting = null }) { vm.delete(note.key) } }
}

@Composable
private fun NoteRow(note: NoteItem, loaded: Boolean, onPlay: () -> Unit, onOpen: () -> Unit, onRename: () -> Unit, onDelete: () -> Unit) {
    val context = LocalContext.current
    val locale = LocalConfiguration.current.locales[0]
    val date = remember(note.recordedAt, locale) {
        DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
            .format(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault()))
    }
    var menuOpen by remember { mutableStateOf(false) }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val small = MaterialTheme.typography.bodySmall
    val unreadLabel = stringResource(R.string.unread)

    Row(
        Modifier.fillMaxWidth()
            .background(if (loaded) MaterialTheme.colorScheme.surfaceContainerHigh else Color.Transparent)
            .clickable(onClick = onPlay)
            .padding(start = 8.dp, top = 12.dp, bottom = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier.size(8.dp).background(if (note.unread) StatusOn else Color.Transparent, CircleShape)
                .then(if (note.unread) Modifier.semantics { contentDescription = unreadLabel } else Modifier),
        )
        Spacer(Modifier.size(8.dp))
        Column(Modifier.weight(1f)) {
            Text(note.title, maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyLarge)
            Text(date, style = small, color = muted)
            if (!note.named) Text(stringResource(R.string.not_processed), style = small, color = muted)
            note.error?.let { Text(it, style = small, color = MaterialTheme.colorScheme.error, maxLines = 3, overflow = TextOverflow.Ellipsis) }
        }
        Column(Modifier.padding(start = 8.dp), horizontalAlignment = Alignment.End) {
            Text(note.durationMs?.let { formatDuration(it) }.orEmpty(), style = MaterialTheme.typography.labelLarge)
            Text(note.size?.let { Formatter.formatShortFileSize(context, it) }.orEmpty(), style = small, color = muted)
        }
        Box {
            IconButton(onClick = { menuOpen = true }) { Icon(Icons.Filled.MoreVert, stringResource(R.string.more)) }
            DropdownMenu(expanded = menuOpen, onDismissRequest = { menuOpen = false }) {
                DropdownMenuItem(text = { Text(stringResource(R.string.open_transcript)) }, onClick = { menuOpen = false; onOpen() })
                DropdownMenuItem(text = { Text(stringResource(R.string.rename)) }, onClick = { menuOpen = false; onRename() })
                DropdownMenuItem(text = { Text(stringResource(R.string.delete)) }, onClick = { menuOpen = false; onDelete() })
            }
        }
    }
}
