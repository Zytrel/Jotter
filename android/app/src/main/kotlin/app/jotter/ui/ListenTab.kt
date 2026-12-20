package app.jotter.ui

import android.text.format.Formatter
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.material3.PlainTooltip
import androidx.compose.material3.TooltipBox
import androidx.compose.material3.TooltipDefaults
import androidx.compose.material3.rememberTooltipState
import app.jotter.cloud.DriveUiState
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.material.icons.filled.CloudDone
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.CloudQueue
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Description
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.Share
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.runtime.saveable.rememberSaveable
import app.jotter.CloudState
import android.content.ActivityNotFoundException
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalContentColor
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
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import kotlinx.coroutines.launch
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
    cloud: CloudIndicator?,
    refreshing: Boolean,
    onRefresh: () -> Unit,
    onCloud: () -> Unit,
    onProcess: () -> Unit,
    onTrash: () -> Unit,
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
            cloud?.let { CloudButton(it, onCloud) }
            RefreshButton(refreshing, onRefresh)
            Box {
                IconButton(onClick = { moreOpen = true }) { Icon(Icons.Filled.MoreVert, stringResource(R.string.more)) }
                DropdownMenu(expanded = moreOpen, onDismissRequest = { moreOpen = false }) {
                    DropdownMenuItem(text = { Text(stringResource(R.string.process_now)) }, onClick = { moreOpen = false; onProcess() })
                    DropdownMenuItem(text = { Text(stringResource(R.string.recently_deleted)) }, onClick = { moreOpen = false; onTrash() })
                    DropdownMenuItem(text = { Text(stringResource(R.string.settings)) }, onClick = { moreOpen = false; onSettings() })
                }
            }
        },
    )
}

/** What the cloud icon in the list's top bar shows; only exists while Google Drive sync is on. */
sealed interface CloudIndicator {
    data object Ok : CloudIndicator
    /** A sync is running: the cloud pulses; a past error is hidden until this run ends. */
    data object Syncing : CloudIndicator
    data object Offline : CloudIndicator
    data object SignInNeeded : CloudIndicator
    /** The last sync failed; [reason] is already worded (English: provider errors are not translated). */
    data class Failed(val reason: String) : CloudIndicator

    companion object {
        fun of(drive: DriveUiState, online: Boolean): CloudIndicator? = when {
            !drive.signedIn -> null
            drive.syncing -> Syncing
            !online -> Offline
            drive.needsSignIn -> SignInNeeded
            drive.error != null -> Failed(drive.error)
            else -> Ok
        }
    }
}

private val SineInOut = CubicBezierEasing(0.37f, 0f, 0.63f, 1f)

/** Small cloud: normal while Google Drive works, red and crossed out when offline or the sync failed. Opens the Drive settings. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun CloudButton(cloud: CloudIndicator, onClick: () -> Unit) {
    val description = when (cloud) {
        CloudIndicator.Ok -> stringResource(R.string.drive_status_on)
        CloudIndicator.Syncing -> stringResource(R.string.drive_status_syncing)
        CloudIndicator.Offline -> stringResource(R.string.drive_status_off, stringResource(R.string.drive_offline))
        CloudIndicator.SignInNeeded -> stringResource(R.string.drive_status_off, stringResource(R.string.drive_sign_in_needed))
        is CloudIndicator.Failed -> stringResource(R.string.drive_status_off, cloud.reason)
    }
    TooltipBox(
        positionProvider = TooltipDefaults.rememberPlainTooltipPositionProvider(),
        tooltip = { PlainTooltip { Text(description) } },
        state = rememberTooltipState(),
    ) {
        // Like the desktop: an accent outline fades in and out (0.1 to 1, one second each way) while Drive syncs.
        val pulse = if (cloud == CloudIndicator.Syncing) {
            rememberInfiniteTransition(label = "drive-sync").animateFloat(
                initialValue = 0.1f,
                targetValue = 1f,
                animationSpec = infiniteRepeatable(tween(1000, easing = SineInOut), RepeatMode.Reverse),
                label = "pulse",
            )
        } else null
        IconButton(onClick = onClick) {
            CloudGlyph(
                alert = cloud != CloudIndicator.Ok && cloud != CloudIndicator.Syncing,
                accent = MaterialTheme.colorScheme.primary,
                pulse = { pulse?.value ?: 0f },
                color = LocalContentColor.current,
                danger = MaterialTheme.colorScheme.error,
                background = MaterialTheme.colorScheme.surface,
                modifier = Modifier.size(24.dp).semantics { contentDescription = description },
            )
        }
    }
}

/** Always there: rescan the folder, sync with Google Drive when it is on, process new recordings. Turns while it runs. */
@Composable
private fun RefreshButton(refreshing: Boolean, onClick: () -> Unit) {
    val angle = remember { Animatable(0f) }
    LaunchedEffect(refreshing) {
        if (refreshing) {
            while (true) angle.animateTo(angle.value + 360f, tween(800, easing = LinearEasing))
        } else if (angle.value % 360f != 0f) {
            // Finish the turn instead of snapping back.
            val target = (kotlin.math.floor(angle.value / 360f) + 1) * 360f
            angle.animateTo(target, tween(((target - angle.value) / 360f * 800).toInt(), easing = LinearEasing))
            angle.snapTo(0f)
        }
    }
    // A tap while it runs just joins the running refresh.
    IconButton(onClick = onClick) {
        val description = stringResource(R.string.refresh)
        RefreshGlyph(angle.value, LocalContentColor.current, Modifier.size(24.dp).semantics { contentDescription = description })
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ListenTab(state: UiState, vm: MainViewModel, query: String, sort: SortOrder, onOpen: (String) -> Unit) {
    if (!state.settings.folderSet || state.folderLost) return
    val context = LocalContext.current
    var expanded by rememberSaveable { mutableStateOf<String?>(null) }
    var renaming by remember { mutableStateOf<NoteItem?>(null) }
    var deleting by remember { mutableStateOf<NoteItem?>(null) }
    val notes = remember(state.notes, query, sort) {
        val q = query.trim()
        state.notes.filter { it.title.contains(q, true) || it.fileName.contains(q, true) }.sortedWith(sort.comparator)
    }

    if (notes.isEmpty()) {
        Text(stringResource(if (state.notes.isEmpty()) R.string.no_notes else R.string.no_matches), Modifier.padding(16.dp))
    }
    var refreshing by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    PullToRefreshBox(
        isRefreshing = refreshing,
        onRefresh = { scope.launch { refreshing = true; try { vm.refreshNow() } finally { refreshing = false } } },
        modifier = Modifier.fillMaxSize(),
    ) {
    LazyColumn(Modifier.fillMaxSize()) {
        items(notes, key = { it.key }) { note ->
            NoteRow(
                note,
                expanded = expanded == note.key,
                onToggle = {
                    if (expanded == note.key) expanded = null else { expanded = note.key; vm.load(note.key) }
                },
                onShare = {
                    val intent = vm.shareIntent(note.key)
                    if (intent != null) try { context.startActivity(intent) } catch (_: ActivityNotFoundException) { }
                },
                onRename = { renaming = note },
                onDelete = { deleting = note },
                onRetranscribe = { vm.select(note.key); vm.retranscribe() },
                onOpen = { onOpen(note.key) },
            )
            HorizontalDivider()
        }
    }
    }

    renaming?.let { note -> RenameDialog(note.title, onDismiss = { renaming = null }) { vm.rename(note.key, it) } }
    deleting?.let { note ->
        DeleteDialog(note.title, toTrash = state.settings.trash, onDismiss = { deleting = null }) { vm.delete(note.key) }
    }
}

/** One recording: a summary line; the selected row unfolds its actions underneath. */
@Composable
private fun NoteRow(
    note: NoteItem,
    expanded: Boolean,
    onToggle: () -> Unit,
    onShare: () -> Unit,
    onRename: () -> Unit,
    onDelete: () -> Unit,
    onRetranscribe: () -> Unit,
    onOpen: () -> Unit,
) {
    val context = LocalContext.current
    val locale = LocalConfiguration.current.locales[0]
    val date = remember(note.recordedAt, locale) {
        DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
            .format(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault()))
    }
    var moreOpen by remember { mutableStateOf(false) }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val small = MaterialTheme.typography.bodySmall
    val unreadLabel = stringResource(R.string.unread)
    val meta = listOfNotNull(
        note.durationMs?.let { formatDuration(it) },
        note.size?.let { Formatter.formatShortFileSize(context, it) },
    ).joinToString(" · ")

    Column(Modifier.fillMaxWidth().background(if (expanded) MaterialTheme.colorScheme.surfaceContainerHigh else Color.Transparent)) {
        Row(
            Modifier.fillMaxWidth().clickable(onClick = onToggle).padding(start = 8.dp, end = 16.dp, top = 12.dp, bottom = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(
                Modifier.size(8.dp).background(if (note.unread) StatusOn else Color.Transparent, CircleShape)
                    .then(if (note.unread) Modifier.semantics { contentDescription = unreadLabel } else Modifier),
            )
            Spacer(Modifier.size(8.dp))
            Column(Modifier.weight(1f)) {
                Text(note.title, maxLines = if (expanded) 4 else 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyLarge)
                Text(date, style = small, color = muted)
                if (meta.isNotEmpty()) Text(meta, style = small, color = muted)
                if (!note.named) Text(stringResource(R.string.not_processed), style = small, color = muted)
                note.error?.let { Text(it, style = small, color = MaterialTheme.colorScheme.error, maxLines = 3, overflow = TextOverflow.Ellipsis) }
            }
            Spacer(Modifier.size(8.dp))
            when (note.cloud) {
                CloudState.Done -> Icon(Icons.Filled.CloudDone, stringResource(R.string.cloud_done), tint = StatusOn)
                CloudState.Pending -> Icon(Icons.Filled.CloudQueue, stringResource(R.string.cloud_pending), tint = muted)
                CloudState.Error -> Icon(Icons.Filled.CloudOff, stringResource(R.string.cloud_error), tint = MaterialTheme.colorScheme.error)
            }
        }
        AnimatedVisibility(expanded) {
            Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), horizontalArrangement = Arrangement.SpaceEvenly) {
                IconButton(onClick = onShare) { Icon(Icons.Filled.Share, stringResource(R.string.share)) }
                IconButton(onClick = onDelete) { Icon(Icons.Filled.Delete, stringResource(R.string.delete)) }
                IconButton(onClick = onRename) { Icon(Icons.Filled.Edit, stringResource(R.string.rename)) }
                Box {
                    IconButton(onClick = { moreOpen = true }) { Icon(Icons.Filled.MoreVert, stringResource(R.string.more)) }
                    DropdownMenu(expanded = moreOpen, onDismissRequest = { moreOpen = false }) {
                        DropdownMenuItem(text = { Text(stringResource(R.string.retranscribe)) }, onClick = { moreOpen = false; onRetranscribe() })
                    }
                }
                IconButton(onClick = onOpen) { Icon(Icons.Filled.Description, stringResource(R.string.open_transcript)) }
            }
        }
    }
}
