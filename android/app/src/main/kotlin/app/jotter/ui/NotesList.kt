package app.jotter.ui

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
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Sort
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.MoreVert
import app.jotter.CloudState
import app.jotter.core.NoteInfo
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.text.font.FontWeight
import java.time.DayOfWeek
import java.time.LocalDate
import java.time.temporal.TemporalAdjusters
import java.time.temporal.WeekFields
import app.jotter.MainViewModel
import app.jotter.NoteItem
import app.jotter.R
import app.jotter.UiState
import app.jotter.core.NoteSearch
import app.jotter.core.Panes
import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.ui.draw.clip
import androidx.compose.ui.unit.Dp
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

/** The app's name and the number of recordings, with search and sorting; [query] is null while the search field is closed. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun NotesTopBar(
    /** Null while the folder is still being read. */
    count: Int?,
    query: String?,
    onQuery: (String?) -> Unit,
    sort: SortOrder,
    onSort: (SortOrder) -> Unit,
    cloud: CloudIndicator?,
    refreshing: Boolean,
    onRefresh: () -> Unit,
    onCloud: () -> Unit,
    /** Null while the cloud service is off or has no usable key: nothing can be processed then. */
    onProcess: (() -> Unit)?,
    onTrash: () -> Unit,
    onSettings: () -> Unit,
    /** Width of the list's pane where the list stands beside the note (tablet); null on a phone, where it has the screen. */
    paneWidth: Dp? = null,
) {
    // In a pane there is less room: sorting moves into the menu, and the feather only shows where it fits.
    val inPane = paneWidth != null
    val feather = paneWidth == null || paneWidth >= Panes.FEATHER_FROM.dp
    val paneColor = MaterialTheme.colorScheme.surfaceContainer
    var sortOpen by remember { mutableStateOf(false) }
    var moreOpen by remember { mutableStateOf(false) }
    val focus = remember { FocusRequester() }

    TopAppBar(
        colors = if (inPane) TopAppBarDefaults.topAppBarColors(containerColor = paneColor, scrolledContainerColor = paneColor) else TopAppBarDefaults.topAppBarColors(),
        title = {
            if (query == null) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    if (feather) {
                        Icon(painterResource(R.drawable.ic_stat_feather), null, Modifier.size(26.dp), tint = Gold)
                        Spacer(Modifier.size(10.dp))
                    }
                    Column {
                        Text(stringResource(R.string.app_name), maxLines = 1)
                        if (count != null) {
                            Text(
                                pluralStringResource(R.plurals.recordings, count, count),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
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
            if (!inPane) Box {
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
                    if (onProcess != null) {
                        DropdownMenuItem(text = { Text(stringResource(R.string.process_now)) }, onClick = { moreOpen = false; onProcess() })
                    }
                    DropdownMenuItem(text = { Text(stringResource(R.string.recently_deleted)) }, onClick = { moreOpen = false; onTrash() })
                    DropdownMenuItem(text = { Text(stringResource(R.string.settings)) }, onClick = { moreOpen = false; onSettings() })
                    if (inPane) {
                        HorizontalDivider()
                        Text(
                            stringResource(R.string.sort),
                            Modifier.padding(start = 12.dp, top = 10.dp, bottom = 4.dp),
                            style = MaterialTheme.typography.labelMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        SortOrder.entries.forEach { order ->
                            DropdownMenuItem(
                                text = { Text(stringResource(order.label)) },
                                trailingIcon = { if (order == sort) Icon(Icons.Filled.Check, null) },
                                onClick = { moreOpen = false; onSort(order) },
                            )
                        }
                    }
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
fun CloudButton(cloud: CloudIndicator, onClick: () -> Unit) {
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
fun RefreshButton(refreshing: Boolean, onClick: () -> Unit) {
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

/**
 * Which heading a recording goes under while the list is sorted by time: the narrowest that fits (yesterday also when that
 * was last week, month or year). The week begins on
 * [firstDayOfWeek] and may reach back into last month or year; a day in the future counts as today. Same rule as the
 * desktop app (Jotter.Core NoteGroups).
 */
private fun dayGroup(day: LocalDate, today: LocalDate, firstDayOfWeek: DayOfWeek): Int = when {
    !day.isBefore(today) -> R.string.group_today
    day == today.minusDays(1) -> R.string.group_yesterday
    !day.isBefore(today.with(TemporalAdjusters.previousOrSame(firstDayOfWeek))) -> R.string.group_week
    day.year != today.year -> R.string.group_older
    day.month == today.month -> R.string.group_month
    else -> R.string.group_year
}

/** The recordings under Today / Yesterday / This week / This month / This year / Older (no headings when not sorted by time). A tap opens a note. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun NotesList(
    state: UiState, vm: MainViewModel, loading: Boolean, query: String, sort: SortOrder, listState: LazyListState,
    /** The list stands beside the open note (tablet): rows are set in a little and [selectedKey] is marked. */
    inPane: Boolean = false,
    selectedKey: String? = null,
    onOpen: (String) -> Unit,
) {
    if (!state.settings.folderSet || state.folderLost) return
    val notes = remember(state.notes, query, sort) {
        // Every word must be in the name (which holds the title); case and accents do not matter, as in the Windows app.
        val terms = NoteSearch.terms(query)
        state.notes.filter { NoteSearch.matches(it.fileName, terms) }.sortedWith(sort.comparator)
    }
    // A list that is at the top stays there when recordings are added: the LazyColumn would otherwise keep the old first item
    // in view and leave the new ones above it. Also covers recordings added while another screen was open.
    remember(notes) {
        Snapshot.withoutReadObservation {
            if (listState.firstVisibleItemIndex == 0 && listState.firstVisibleItemScrollOffset == 0) listState.requestScrollToItem(0)
        }
    }
    val grouped = sort == SortOrder.Newest || sort == SortOrder.Oldest
    val today = remember(state.notes) { LocalDate.now() }
    val firstDayOfWeek = WeekFields.of(LocalConfiguration.current.locales[0]).firstDayOfWeek

    // Only after a moment, so that a quick read does not flash "Working".
    var slow by remember { mutableStateOf(false) }
    LaunchedEffect(loading) {
        slow = false
        if (loading) {
            delay(WORKING_AFTER_MS)
            slow = true
        }
    }

    if (notes.isEmpty() && (!loading || slow)) {
        Text(
            stringResource(if (loading) R.string.working else if (state.notes.isEmpty()) R.string.no_notes else R.string.no_matches),
            Modifier.padding(20.dp),
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
    var refreshing by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    PullToRefreshBox(
        isRefreshing = refreshing,
        onRefresh = { scope.launch { refreshing = true; try { vm.refreshNow() } finally { refreshing = false } } },
        modifier = Modifier.fillMaxSize(),
    ) {
        // Room at the end, so the record button never covers the last recording.
        LazyColumn(Modifier.fillMaxSize(), state = listState, contentPadding = PaddingValues(bottom = 128.dp)) {
            var last = 0
            notes.forEach { note ->
                val group = if (!grouped) 0 else dayGroup(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault()).toLocalDate(), today, firstDayOfWeek)
                if (group != 0 && group != last) {
                    last = group
                    item(key = "\u0000$group", contentType = "group") { GroupHeading(stringResource(group)) }
                }
                item(key = note.key, contentType = "note") {
                    NoteRow(note, timeOnly = group == R.string.group_today || group == R.string.group_yesterday, cloud = state.cloudReady, inPane = inPane, selected = inPane && note.key == selectedKey, onOpen = { onOpen(note.key) })
                }
            }
        }
    }
}

private const val WORKING_AFTER_MS = 300L

@Composable
private fun GroupHeading(text: String) {
    Text(
        text,
        Modifier.fillMaxWidth().padding(start = 24.dp, end = 20.dp, top = 16.dp, bottom = 6.dp).semantics { heading() },
        style = MaterialTheme.typography.labelMedium,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
    )
}

/**
 * One recording: gold dot while new, title, and when it was recorded; [timeOnly] under a heading that already names the day.
 * Without [cloud] (service off or no usable key) a recording is just a recording: nothing about waiting for transcription.
 */
@Composable
private fun NoteRow(note: NoteItem, timeOnly: Boolean, cloud: Boolean, inPane: Boolean, selected: Boolean, onOpen: () -> Unit) {
    val locale = LocalConfiguration.current.locales[0]
    val date = remember(note.recordedAt, locale, timeOnly) {
        val format = if (timeOnly) DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT) else DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT)
        format.withLocale(locale).format(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault()))
    }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val small = MaterialTheme.typography.bodySmall
    val unreadLabel = stringResource(R.string.unread)
    val meta = listOfNotNull(
        date,
        note.durationMs?.let { formatDuration(it) },
        note.size?.let { NoteInfo.size(it, locale) },
    ).joinToString("  ·  ")

    // The mark moves softly from one recording to the next.
    val mark by animateColorAsState(SelectedRow.copy(alpha = if (selected) 1f else 0f), label = "selected")
    Row(
        (if (inPane) Modifier.fillMaxWidth().padding(horizontal = 8.dp).clip(RoundedCornerShape(12.dp)).background(mark) else Modifier.fillMaxWidth())
            .clickable(onClick = onOpen)
            .padding(start = if (inPane) 4.dp else 8.dp, end = if (inPane) 12.dp else 20.dp, top = 11.dp, bottom = 11.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier.size(8.dp).background(if (note.unread) Gold else Color.Transparent, CircleShape)
                .then(if (note.unread) Modifier.semantics { contentDescription = unreadLabel } else Modifier),
        )
        Spacer(Modifier.size(8.dp))
        Column(Modifier.weight(1f)) {
            Text(
                note.title,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
                style = MaterialTheme.typography.bodyLarge,
                fontWeight = if (note.unread) FontWeight.SemiBold else FontWeight.Normal,
            )
            Text(meta, Modifier.padding(top = 2.dp), style = small, color = muted)
            if (!note.named && cloud) Text(stringResource(R.string.not_processed), style = small, color = muted)
            note.error?.let { Text(it, style = small, color = MaterialTheme.colorScheme.error, maxLines = 3, overflow = TextOverflow.Ellipsis) }
        }
        // Only what needs attention gets an icon: a finished recording has none.
        val waiting = cloud && note.cloud == CloudState.Pending
        val failed = note.cloud == CloudState.Error
        // Only set stars show here; setting and removing happens on the note's screen.
        if (note.starred) {
            Spacer(Modifier.size(8.dp))
            Icon(Icons.Filled.Star, stringResource(R.string.starred), Modifier.size(18.dp), tint = Gold)
        }
        if (waiting || failed) Spacer(Modifier.size(if (note.starred) 12.dp else 8.dp))
        if (waiting) Icon(Icons.Filled.Schedule, stringResource(R.string.cloud_pending), Modifier.size(18.dp), tint = muted)
        if (failed) Icon(Icons.Filled.Warning, stringResource(R.string.cloud_error), Modifier.size(18.dp), tint = MaterialTheme.colorScheme.error)
    }
}
