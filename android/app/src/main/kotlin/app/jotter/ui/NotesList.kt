package app.jotter.ui

import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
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
import app.jotter.CloudState
import app.jotter.core.NoteInfo
import androidx.compose.material.icons.filled.Star
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.material3.pulltorefresh.rememberPullToRefreshState
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.PlaceholderVerticalAlign
import androidx.compose.ui.text.Placeholder
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.foundation.text.InlineTextContent
import androidx.compose.foundation.text.appendInlineContent
import androidx.compose.material.icons.outlined.StarOutline
import androidx.compose.ui.unit.em
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.PaddingValues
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
import app.jotter.core.NoteFilter
import app.jotter.core.NoteSearch
import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.ui.draw.clip
import java.time.Instant
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.UploadFile
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.SwipeToDismissBox
import androidx.compose.material3.SwipeToDismissBoxValue
import androidx.compose.material3.rememberSwipeToDismissBoxState
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.style.TextAlign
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

/** The app's name, Drive while it is on, and the settings. Search and filters stand below, see [NotesFilterRow]. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun NotesTopBar(
    cloud: CloudIndicator?,
    onCloud: () -> Unit,
    onSettings: () -> Unit,
    onImport: () -> Unit,
    /** The list stands beside the note (tablet). */
    inPane: Boolean = false,
) {
    val paneColor = MaterialTheme.colorScheme.surfaceContainer
    TopAppBar(
        colors = if (inPane) TopAppBarDefaults.topAppBarColors(containerColor = paneColor, scrolledContainerColor = paneColor) else TopAppBarDefaults.topAppBarColors(),
        title = {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(painterResource(R.drawable.ic_stat_feather), null, Modifier.size(28.dp), tint = Gold)
                Spacer(Modifier.size(10.dp))
                Text(stringResource(R.string.app_name), style = MaterialTheme.typography.headlineSmall, maxLines = 1)
            }
        },
        actions = {
            cloud?.let { CloudButton(it, onCloud) }
            IconButton(onClick = onImport) { Icon(Icons.Filled.UploadFile, stringResource(R.string.import_audio)) }
            IconButton(onClick = onSettings) { Icon(Icons.Filled.Settings, stringResource(R.string.settings)) }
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
    unreadOnly: Boolean, starredOnly: Boolean, longOnly: Boolean,
    /** The note that stays listed although the filters do not let it through: the open one beside the list. */
    keepKey: String?,
    /** The list stands beside the open note (tablet): rows are set in a little and [selectedKey] is marked. */
    inPane: Boolean = false,
    selectedKey: String? = null,
    onOpen: (String) -> Unit,
) {
    if (!state.settings.folderSet || state.folderLost) return
    val notes = remember(state.notes, query, sort, unreadOnly, starredOnly, longOnly, keepKey, state.hidden) {
        // Every word must be in the name (which holds the title); case and accents do not matter, as in the Windows app.
        val terms = NoteSearch.terms(query)
        state.notes.filter {
            it.key !in state.hidden && (!longOnly || (it.durationMs ?: 0L) >= LONG_MS) &&
                NoteFilter.shows(it.unread, it.starred, open = it.key == keepKey, unreadOnly, starredOnly) && NoteSearch.matches(it.fileName, terms)
        }.sortedWith(sort.comparator)
    }
    // A list that is at the top stays there when recordings are added: the LazyColumn would otherwise keep the old first item
    // in view and leave the new ones above it. Also covers recordings added while another screen was open.
    remember(notes) {
        Snapshot.withoutReadObservation {
            if (listState.firstVisibleItemIndex == 0 && listState.firstVisibleItemScrollOffset == 0) listState.requestScrollToItem(0)
        }
    }
    val grouped = sort == SortOrder.Newest || sort == SortOrder.Oldest
    val view = LocalView.current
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

    var refreshing by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val pull = rememberPullToRefreshState()
    PullToRefreshBox(
        state = pull,
        indicator = { MicRefreshIndicator(pull, refreshing, Modifier.align(Alignment.TopCenter)) },
        isRefreshing = refreshing,
        onRefresh = { scope.launch { refreshing = true; try { vm.refreshNow(); delay(REFRESH_SHOWN_MS) } finally { refreshing = false } } },
        modifier = Modifier.fillMaxSize(),
    ) {
        // Room at the end, so the record button never covers the last recording.
        LazyColumn(Modifier.fillMaxSize(), state = listState, contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 128.dp)) {
            if (notes.isEmpty() && (!loading || slow)) item(key = "\u0000empty") { EmptyList(state, loading, unreadOnly, starredOnly) }
            val groups = notes.map { note ->
                if (!grouped) 0 else dayGroup(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault()).toLocalDate(), today, firstDayOfWeek)
            }
            notes.forEachIndexed { i, note ->
                val group = groups[i]
                val first = i == 0 || groups[i - 1] != group
                val last = i == notes.lastIndex || groups[i + 1] != group
                if (first && group != 0) item(key = "\u0000$group", contentType = "group") { GroupHeading(stringResource(group)) }
                item(key = note.key, contentType = "note") {
                    val top = if (first) 20.dp else 0.dp
                    val bottom = if (last) 20.dp else 0.dp
                    Box(Modifier.animateItem().padding(bottom = if (last) 0.dp else 2.dp).clip(RoundedCornerShape(top, top, bottom, bottom))) {
                        Swipeable(note.starred, onStar = { view.tick(); vm.toggleStar(note.key) }, onDelete = { view.tick(); vm.swipeDelete(note.key) }) {
                            NoteRow(
                                note, timeOnly = group == R.string.group_today || group == R.string.group_yesterday, cloud = state.canTranscribe,
                                busy = note.key == state.processingKey, selected = inPane && note.key == selectedKey, onOpen = { onOpen(note.key) },
                            )
                        }
                    }
                }
            }
        }
    }
}

/** Why there is nothing to see, in the middle of the screen. */
@Composable
private fun EmptyList(state: UiState, loading: Boolean, unreadOnly: Boolean, starredOnly: Boolean) {
    val noStars = starredOnly && state.notes.none { it.starred }
    Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 72.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        if (!loading) Icon(painterResource(R.drawable.ic_stat_feather), null, Modifier.padding(bottom = 16.dp).size(64.dp), tint = Gold)
        Text(
            stringResource(
                when {
                    loading -> R.string.working
                    state.notes.isEmpty() -> R.string.no_notes
                    noStars -> R.string.no_starred
                    unreadOnly && state.notes.none { it.unread } -> R.string.no_unread
                    else -> R.string.no_matches
                },
            ),
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = TextAlign.Center,
        )
        if (!loading && state.notes.isNotEmpty() && noStars) StarHint()
    }
}

/** A row that is pulled to the right for the star and to the left to delete. It always comes back: what follows removes it. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun Swipeable(starred: Boolean, onStar: () -> Unit, onDelete: () -> Unit, content: @Composable () -> Unit) {
    val star by rememberUpdatedState(onStar)
    val delete by rememberUpdatedState(onDelete)
    val swipe = rememberSwipeToDismissBoxState(
        confirmValueChange = {
            if (it == SwipeToDismissBoxValue.StartToEnd) star()
            if (it == SwipeToDismissBoxValue.EndToStart) delete()
            false
        },
        positionalThreshold = { it * 0.35f },
    )
    SwipeToDismissBox(
        state = swipe,
        backgroundContent = {
            val direction = swipe.dismissDirection
            if (direction == SwipeToDismissBoxValue.Settled) return@SwipeToDismissBox
            val toStar = direction == SwipeToDismissBoxValue.StartToEnd
            Box(
                Modifier.fillMaxSize().background(if (toStar) Gold.copy(alpha = 0.3f) else MaterialTheme.colorScheme.errorContainer).padding(horizontal = 24.dp),
                contentAlignment = if (toStar) Alignment.CenterStart else Alignment.CenterEnd,
            ) {
                if (toStar) Icon(if (starred) Icons.Outlined.StarOutline else Icons.Filled.Star, stringResource(if (starred) R.string.star_remove else R.string.star_add))
                else Icon(Icons.Filled.Delete, stringResource(R.string.delete), tint = MaterialTheme.colorScheme.onErrorContainer)
            }
        },
    ) { content() }
}

private const val WORKING_AFTER_MS = 300L
private const val REFRESH_SHOWN_MS = 700L
/** From this length on a recording counts as long (filter "Long"). */
private const val LONG_MS = 120_000L

/** How to star a recording; the star in the sentence is drawn as the button looks. */
@Composable
private fun StarHint() {
    val hint = stringResource(R.string.no_starred_hint)
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    Text(
        buildAnnotatedString {
            append(hint.substringBefore(STAR))
            appendInlineContent("star", STAR)
            append(hint.substringAfter(STAR))
        },
        Modifier.padding(top = 4.dp),
        style = MaterialTheme.typography.bodyMedium,
        color = muted,
        inlineContent = mapOf(
            "star" to InlineTextContent(Placeholder(1.2.em, 1.2.em, PlaceholderVerticalAlign.TextCenter)) {
                Icon(Icons.Outlined.StarOutline, null, Modifier.fillMaxSize(), tint = muted)
            },
        ),
    )
}

private const val STAR = "☆"

@Composable
private fun GroupHeading(text: String) {
    Text(
        text,
        Modifier.fillMaxWidth().padding(start = 4.dp, top = 18.dp, bottom = 8.dp).semantics { heading() },
        style = MaterialTheme.typography.labelLarge,
        color = GoldText,
    )
}

/**
 * One recording: title (with a gold dot while new), how its text begins, and when it was recorded; [timeOnly] under a heading
 * that already names the day. Without [cloud] (nothing can transcribe) a recording is just a recording.
 */
@Composable
private fun NoteRow(note: NoteItem, timeOnly: Boolean, cloud: Boolean, busy: Boolean, selected: Boolean, onOpen: () -> Unit) {
    val locale = LocalConfiguration.current.locales[0]
    val date = remember(note.recordedAt, locale, timeOnly) {
        val format = if (timeOnly) DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT) else DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT)
        format.withLocale(locale).format(Instant.ofEpochMilli(note.recordedAt).atZone(ZoneId.systemDefault()))
    }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val small = MaterialTheme.typography.bodySmall
    val unreadLabel = stringResource(R.string.unread)
    val meta = listOfNotNull(date, note.durationMs?.let { formatDuration(it) }).joinToString("  ·  ")

    // The mark moves softly from one recording to the next.
    val mark by animateColorAsState(if (selected) SelectedRow else MaterialTheme.colorScheme.surfaceContainer, label = "selected")
    Row(
        Modifier.fillMaxWidth().background(mark).clickable(onClick = onOpen).padding(horizontal = 16.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (note.unread) {
                    Box(Modifier.size(8.dp).background(Gold, CircleShape).semantics { contentDescription = unreadLabel })
                    Spacer(Modifier.size(8.dp))
                }
                Text(
                    note.title,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    style = MaterialTheme.typography.bodyLarge,
                    fontWeight = if (note.unread) FontWeight.SemiBold else FontWeight.Medium,
                )
            }
            val error = note.error
            when {
                busy -> Row(Modifier.padding(top = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                    CircularProgressIndicator(Modifier.size(12.dp), strokeWidth = 2.dp, color = Gold)
                    Spacer(Modifier.size(8.dp))
                    Text(stringResource(R.string.transcribing), style = small, color = muted)
                }
                error != null -> Text(
                    stringResource(if (note.noGeminiCredit) R.string.credit_gemini_title else R.string.transcription_failed),
                    Modifier.padding(top = 2.dp), style = small, color = MaterialTheme.colorScheme.error,
                )
                note.preview.isNotEmpty() -> Text(note.preview, Modifier.padding(top = 2.dp), style = small, color = muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
                !note.named && cloud -> Text(stringResource(R.string.not_processed), Modifier.padding(top = 2.dp), style = small, color = muted)
            }
            Text(meta, Modifier.padding(top = 2.dp), style = small, color = muted)
        }
        if (note.starred) {
            Spacer(Modifier.size(12.dp))
            Icon(Icons.Filled.Star, stringResource(R.string.starred), Modifier.size(18.dp), tint = Gold)
        }
    }
}
