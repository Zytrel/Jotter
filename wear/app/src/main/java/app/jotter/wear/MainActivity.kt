package app.jotter.wear

import android.Manifest
import android.content.Intent
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.animate
import androidx.compose.foundation.ScrollState
import androidx.compose.runtime.produceState
import androidx.compose.ui.input.pointer.util.VelocityTracker
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.withContext
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Velocity
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.wear.compose.material.LocalTextStyle
import androidx.compose.ui.unit.sp
import java.time.LocalDate
import java.time.ZoneId
import java.time.temporal.WeekFields
import java.util.Locale
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.onPlaced
import kotlin.math.abs
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.LinearOutSlowInEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.clickable
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.DrawStyle
import androidx.compose.ui.graphics.drawscope.Fill
import androidx.compose.ui.graphics.drawscope.Stroke
import kotlin.math.sin
import kotlin.math.cos
import kotlin.math.PI
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.graphics.graphicsLayer
import kotlinx.coroutines.launch
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import androidx.wear.compose.material.Chip
import androidx.wear.compose.material.ChipColors
import androidx.wear.compose.material.Colors
import androidx.wear.compose.material.ChipDefaults
import androidx.wear.compose.material.Icon
import androidx.wear.compose.material.MaterialTheme
import androidx.wear.compose.material.Text
import androidx.wear.compose.material.Typography
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.wear.compose.material.TimeText
import androidx.wear.compose.material.Scaffold
import androidx.wear.compose.material.SwipeToDismissBox
import androidx.wear.compose.material.ToggleChip
import androidx.wear.compose.material.ToggleChipColors
import androidx.wear.compose.material.ToggleChipDefaults
import androidx.wear.compose.foundation.ExperimentalWearFoundationApi
import androidx.wear.compose.foundation.rememberActiveFocusRequester
import androidx.wear.compose.foundation.rotary.RotaryScrollableDefaults
import androidx.wear.compose.foundation.rotary.rotaryScrollable
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import kotlinx.coroutines.delay
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.wrapContentHeight
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.MutableState
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.input.rotary.onRotaryScrollEvent
import androidx.compose.ui.res.pluralStringResource
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import androidx.lifecycle.lifecycleScope
import androidx.wear.compose.material.scrollAway
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.derivedStateOf
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.disabled
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.role

class MainActivity : ComponentActivity() {
    /** Set by a tile start without microphone permission; consumed once the activity is visible and may use the microphone. */
    private var recordRequested = false
    private var updateRequested = false
    private var hasPermission by mutableStateOf(false)

    private val permissionLauncher =
        registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { refreshPermission() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // The screen stays on only while a recording runs. It used to stay on for as long as the app was open, also in the
        // menu and in the list, until the battery was empty.
        lifecycleScope.launch {
            Recording.state.collect { state ->
                if (state.keepsScreenOn) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            }
        }
        // A recreated activity or one reopened from the recents list must not start recording again.
        if (savedInstanceState == null && intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY == 0) {
            readIntent(intent)
        }
        val store = NoteStore.get(this)
        lifecycleScope.launch(Dispatchers.IO) { store.tidy() }
        // Opening the app tries right away, even when an earlier retry is still waiting out its backoff.
        SendWorker.enqueue(this, now = true, force = false)
        SendWorker.schedulePeriodic(this)
        refreshPermission()
        val looks = LookStore.get(this)
        lifecycleScope.launch { looks.catchUp() }
        setContent {
            val look = looks.look
            CompositionLocalProvider(LocalLook provides look) {
                MaterialTheme(colors = remember(look) { materialColors(look.colors) }, typography = JotterTypography) {
                    Screen(
                        store = store,
                        hasPermission = hasPermission,
                        onAllow = ::requestPermissions,
                        onRecord = { RecorderService.start(this) },
                        onPause = { Recording.togglePause(this) },
                        onDiscard = { Recording.discard(this) },
                        onSave = { Recording.stop(this) },
                        onOpenOnPhone = { OpenOnPhone.launch(this) },
                    )
                }
            }
        }
        if (!hasPermission && recordRequested) requestPermissions()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        readIntent(intent)
    }

    override fun onStart() {
        super.onStart()
        // What changed on the phone while the watch was out of reach comes now.
        PhoneCheck.ask(this)
        PhoneErase.send(this)   // "Full sync": what the phone has not answered yet; with nothing waiting it is not contacted
        WatchUpdate.get(this).shown()
    }

    override fun onStop() {
        WatchUpdate.get(this).hidden()
        super.onStop()
    }

    override fun onResume() {
        super.onResume()
        refreshPermission()
        WatchUpdate.get(this).resumed()
        if (updateRequested) {
            updateRequested = false
            WatchUpdate.get(this).install()
        }
        if (recordRequested && hasPermission) {
            recordRequested = false
            RecorderService.start(this)
        }
    }

    private fun readIntent(intent: Intent) {
        if (intent.getBooleanExtra(EXTRA_RECORD, false)) recordRequested = true
        if (intent.getBooleanExtra(EXTRA_UPDATE, false)) updateRequested = true
    }

    private fun refreshPermission() {
        hasPermission = ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) ==
            PackageManager.PERMISSION_GRANTED
    }

    private fun requestPermissions() {
        // Notifications are optional: without them only the watch face indicator is missing.
        val wanted = mutableListOf(Manifest.permission.RECORD_AUDIO)
        if (Build.VERSION.SDK_INT >= 33) wanted += Manifest.permission.POST_NOTIFICATIONS
        permissionLauncher.launch(wanted.toTypedArray())
    }

    companion object {
        const val EXTRA_RECORD = "app.jotter.wear.RECORD"
        /** From the notification about a new version: install it. */
        const val EXTRA_UPDATE = "app.jotter.wear.UPDATE"
    }
}

private enum class Page { Main, Menu, Settings, KeepDays, FullSyncOff, Recordings, Note, Transcript, Delete }

/** The look set in the phone app. Colors and shapes below come from it. */
private val LocalLook = staticCompositionLocalOf { WatchLook() }

private val Modern: Boolean @Composable @ReadOnlyComposable get() = LocalLook.current.modern

/** What only shows something: star, menu icons, headings, what still waits. */
private val Secondary: Color @Composable @ReadOnlyComposable get() = Color(LocalLook.current.colors.secondary)
private val SecondaryText: Color @Composable @ReadOnlyComposable get() = Color(LocalLook.current.colors.secondaryText)
private val Ink: Color @Composable @ReadOnlyComposable get() = Color(LocalLook.current.colors.ink)

/** The titles of the pages and the running time: in color, or in "Modern" like all other words. */
private val TitleColor: Color @Composable @ReadOnlyComposable get() = if (Modern) Ink else SecondaryText

/** Room under the big button of the main screen, the same on the tile. */
internal const val UNDER_BUTTON_DP = 32

/** How far the crown turns for one step of volume. */
private const val VOLUME_STEP_PX = 48f

/** For the parts of Wear Compose: switches and radio buttons are something to tap, so they get the primary color throughout. */
private fun materialColors(c: LookColors) = Colors(
    primary = Color(c.primary),
    primaryVariant = Color(c.primary),
    secondary = Color(c.primary),
    secondaryVariant = Color(c.primary),
    background = Color.Transparent,
    surface = Color(c.surface),
    error = Color(c.error),
    onPrimary = Color(c.onPrimary),
    onSecondary = Color(c.onPrimary),
    onBackground = Color(c.ink),
    onSurface = Color(c.ink),
    onSurfaceVariant = Color(c.muted),
    onError = Color(c.page),
)

/** Newsreader, the typeface of Jotter's titles (SIL Open Font License, see THIRD-PARTY-NOTICES.md). */
private val Serif = FontFamily(Font(R.font.newsreader_display, FontWeight.Medium))

private val JotterTypography = Typography(
    title2 = Typography().title2.copy(fontFamily = Serif),
    title3 = Typography().title3.copy(fontFamily = Serif),
    display3 = Typography().display3.copy(fontFamily = Serif),
)

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun Screen(
    store: NoteStore,
    hasPermission: Boolean,
    onAllow: () -> Unit,
    onRecord: () -> Unit,
    onPause: () -> Unit,
    onDiscard: () -> Unit,
    onSave: () -> Unit,
    onOpenOnPhone: () -> Unit,
) {
    val state by Recording.state.collectAsStateWithLifecycle()
    // The open pages, the visible one last. Swiping back or the back button returns to the one before it.
    var pages by remember { mutableStateOf(listOf(Page.Main)) }
    val page = pages.last()
    fun go(next: Page) { pages = pages + next }
    fun back() { if (pages.size > 1) pages = pages.dropLast(1) }
    val context = LocalContext.current
    val pending by store.pendingCount.collectAsStateWithLifecycle()
    val notes by store.notes.collectAsStateWithLifecycle()
    val sending by store.sending.collectAsStateWithLifecycle()
    // The recording that is open in the player or in the delete question.
    var selected by remember { mutableStateOf<WatchNote?>(null) }
    val openNote = selected?.takeIf { Page.Note in pages || Page.Delete in pages }
    // Kept here, not in the list page, which leaves the screen under the player and the delete question: coming back from them
    // finds the list where it was. It follows its first row by key, so a title or a deletion from the phone meanwhile does not
    // move it. Opening the list from the menu starts at the top again.
    var recordingsList by remember { mutableStateOf(LazyListState()) }
    // The phone may confirm it while it is open, so the state on screen follows the store.
    val shownNote = openNote?.let { note -> notes.find { it.id == note.id } ?: note }
    val player = remember(openNote?.id) { openNote?.let { NotePlayer(context, it.audio) } }
    // "Full sync": a recording listed without its audio. Playing it asks the phone for the audio and starts when it is here.
    // Kept here like the list's position: the player page is put on screen anew when it comes out from under the transcript.
    val fetch = remember(openNote?.id) { AudioFetch() }
    // Whether the question about switching "Full sync" off came from switching "Delete after sync" on, which ends it too.
    var fullSyncOffForDelete by remember { mutableStateOf(false) }
    val fetchedAudio by rememberUpdatedState(shownNote?.hasAudio == true)
    LaunchedEffect(fetch, fetch.running, shownNote?.hasAudio) {
        val note = shownNote ?: return@LaunchedEffect
        if (!fetch.running) return@LaunchedEffect
        if (note.hasAudio) {
            fetch.running = false
            if (player?.playing == false && (page == Page.Note || page == Page.Transcript)) player.toggle()
            return@LaunchedEffect
        }
        fetch.failed = false
        if (PhoneFetch.ask(context, note.id)) {
            // The phone answers with the audio itself: some time for it to begin, then for as long as it is coming in.
            delay(FETCH_START_MS)
            while (store.receiving.value == note.id) delay(500)
            delay(1_000)   // the list follows the finished file
        }
        if (!fetchedAudio) {
            fetch.running = false
            fetch.failed = true
        }
    }
    DisposableEffect(player) {
        val id = openNote?.id
        if (id != null) store.hold(id)
        onDispose {
            player?.release()
            if (id != null) store.release(id)
        }
    }
    // No playback behind the watch face or the delete question.
    LifecycleEventEffect(Lifecycle.Event.ON_STOP) { player?.pause() }
    // Reading along is fine: the transcript page does not stop it.
    LaunchedEffect(page) { if (page != Page.Note && page != Page.Transcript) player?.pause() }
    // The list and its menu entry go away with the last recording, and while a new one is being recorded.
    val listAvailable = notes.isNotEmpty() && !state.recording
    LaunchedEffect(listAvailable) {
        if (!listAvailable && Page.Recordings in pages) pages = if (state.recording) listOf(Page.Main) else listOf(Page.Main, Page.Menu)
    }
    val sendState by store.sendTracker.state.collectAsStateWithLifecycle()
    // Collected here, not in the menu, so the menu opens already knowing whether the phone has stopped answering.
    var notConfirmed by remember { mutableStateOf(false) }
    LaunchedEffect(sendState) {
        val wait = sendState.warnInMs(System.currentTimeMillis())
        if (wait == null) {
            notConfirmed = false
        } else {
            if (wait > 0L) notConfirmed = false
            delay(wait)
            notConfirmed = true
        }
    }
    val scope = rememberCoroutineScope()
    val slide = remember(scope) { SheetSlide(scope) }
    // Hidden again before the next recording is opened.
    LaunchedEffect(page) { if (page != Page.Note && page != Page.Transcript) slide.moveTo(0f) }
    // Read when the player opens (one small file, off the main thread) and laid out below the screen, so the slide neither waits
    // for it nor stutters. A newer one from the phone takes its place once it is read.
    val loaded by produceState<Pair<String, String>?>(null, shownNote?.id, shownNote?.transcriptAt) {
        val note = shownNote
        value = if (note == null || !note.hasTranscript) null else note.id to withContext(Dispatchers.IO) { store.transcript(note.id) }
    }
    val transcript = loaded?.takeIf { it.first == shownNote?.id }?.second.orEmpty()
    // Shared by the sheet while it slides and the page it becomes, so both show the same place.
    val transcriptScroll = remember(openNote?.id) { ScrollState(0) }
    fun openTranscript() = slide.settle(open = true) { if (pages.last() == Page.Note) go(Page.Transcript) }
    fun closeTranscript() {
        // The player takes over at once; the transcript slides away above it.
        if (pages.last() == Page.Transcript) back()
        slide.settle(open = false)
    }
    // The menu can be pulled down to the main screen again.
    val menuSlide = remember(scope) { SheetSlide(scope).apply { moveTo(1f) } }
    LaunchedEffect(page) { if (page != Page.Menu) menuSlide.moveTo(1f) }
    fun closeMenu() = menuSlide.settle(open = false) { if (pages.last() == Page.Menu) pages = listOf(Page.Main) }
    // 1 = fully shown. The menu slides in from below after the swipe up; the main page follows the finger meanwhile.
    val menuEnter = remember { Animatable(1f) }
    val drag = remember { Animatable(0f) }
    fun openMenu() {
        scope.launch {
            menuEnter.snapTo(0f)
            pages = listOf(Page.Main, Page.Menu)
            drag.snapTo(0f)
            menuEnter.animateTo(1f, tween(220, easing = FastOutSlowInEasing))
        }
    }
    BackHandler(enabled = page != Page.Main) { if (page == Page.Transcript) closeTranscript() else back() }

    // The background in the middle fading to black at the rim, so it blends into the watch's black bezel.
    val backdropColor = LocalLook.current.colors.page
    val fade = remember(backdropColor) { Brush.radialGradient(0.55f to Color(backdropColor), 1f to Color.Black) }
    // The time makes room: it scrolls away with a list, and the pages of a single recording need the space.
    val timeScroll = remember { mutableStateOf<Modifier>(Modifier) }
    val screenHeight = with(LocalDensity.current) { LocalConfiguration.current.screenHeightDp.dp.toPx() }
    // The list and the transcript keep their place while they are off screen, so how far they have pushed the time away is
    // read from them here: a page coming back never shows the time for a frame before it knows that it is scrolled.
    val listTime = remember(recordingsList) { Modifier.scrollsAwayWith(recordingsList) }
    val sheetTime = remember(transcriptScroll, screenHeight) {
        Modifier.graphicsLayer {
            // Gone once it has left the screen at the top: the transcript keeps its place while it slides down or waits below
            // the screen, and a time that only moved by the scrolled distance would come back into view over the player.
            val scrolled = transcriptScroll.value.toFloat()
            if (scrolled < screenHeight / 4f) translationY = -scrolled else alpha = 0f
        }
    }
    // The player and the delete question have no time: it fades instead of jumping, both ways.
    val pageTimeAlpha by animateFloatAsState(
        if (page == Page.Delete || page == Page.FullSyncOff || page == Page.Note || page == Page.Transcript) 0f else 1f,
        tween(TIME_FADE_MS),
        label = "time",
    )
    // The transcript's time after the transcript was swiped away sideways: it fades where it stood.
    val sheetTimeLeave = remember { Animatable(1f) }
    var sheetTimeLeaving by remember { mutableStateOf(false) }
    val timeText: @Composable () -> Unit = {
        val pageTime = when (page) {
            // The pages over the list fade out the time the list had.
            Page.Recordings, Page.Note, Page.Transcript, Page.Delete -> listTime
            else -> timeScroll.value
        }
        TimeText(pageTime.graphicsLayer { alpha = pageTimeAlpha })
        // The transcript brings its own along as it slides in.
        if (page == Page.Note || page == Page.Transcript || sheetTimeLeaving) {
            TimeText(
                sheetTime.graphicsLayer {
                    translationY = if (sheetTimeLeaving) 0f else (1f - slide.value) * screenHeight
                    alpha = sheetTimeLeave.value
                },
            )
        }
    }
    Scaffold(modifier = Modifier.background(fade), timeText = timeText) {
        // [behind]: the page only shows through under the one being swiped away.
        @Composable
        fun Render(p: Page, behind: Boolean) = when (p) {
            Page.Menu -> PullDownToClose(
                slide = menuSlide,
                backdrop = fade,
                active = !behind,
                onClose = { closeMenu() },
                underneath = { MainPage(state, hasPermission, onAllow, onRecord, onPause, onDiscard, onSave, onMenu = {}) },
            ) { pulled ->
                MenuPage(
                    modifier = pulled.graphicsLayer {
                        alpha = menuEnter.value
                        translationY = (1f - menuEnter.value) * 56.dp.toPx()
                    },
                    pending = pending,
                    problem = sendProblem(sendState.status, notConfirmed),
                    hasRecordings = listAvailable,
                    onOpenOnPhone = onOpenOnPhone,
                    onRecordings = { recordingsList = LazyListState(); go(Page.Recordings) },
                    onSettings = { go(Page.Settings) },
                )
            }
            Page.Settings -> SettingsPage(
                onKeepDays = { go(Page.KeepDays) },
                onFullSyncOff = { withDelete -> fullSyncOffForDelete = withDelete; go(Page.FullSyncOff) },
            )
            Page.FullSyncOff -> {
                fun off() {
                    WatchSettings.get(context).setFullSync(false)
                    // Asked because "Delete after sync" was switched on: that happens now, with the answer. The X and swiping
                    // the question away leave both switches as they were.
                    if (fullSyncOffForDelete) WatchSettings.get(context).setDeleteAfterSync(true)
                    PhoneErase.send(context)
                    // Only here: the phone app keeps everything.
                    scope.launch(Dispatchers.IO) { store.removeSent(); store.tidy() }
                    back()
                }
                FullSyncOffPage(onCancel = { back() }, onRemove = { off() })
            }
            Page.KeepDays -> KeepDaysPage()
            Page.Recordings -> RecordingsPage(
                list = recordingsList,
                notes = notes,
                sending = sending,
                pending = pending,
                sendStatus = sendState.status,
                problem = sendProblem(sendState.status, notConfirmed),
                // A second tap while sending would stop the running pass and send its note again.
                onSendNow = { if (!NoteSender.isSending) SendWorker.enqueue(context, now = true, manual = true) },
                onOpen = { selected = it; go(Page.Note) },
                onDelete = { selected = it; go(Page.Delete) },
            )
            Page.Note, Page.Transcript -> if (shownNote != null && player != null) {
                NoteWithTranscript(
                    note = shownNote,
                    player = player,
                    fetch = fetch,
                    transcript = transcript,
                    scroll = transcriptScroll,
                    slide = slide,
                    backdrop = fade,
                    open = p == Page.Transcript,
                    withSheet = !behind,
                    onOpen = { openTranscript() },
                    onClose = { closeTranscript() },
                )
            } else Unit
            Page.Delete -> if (shownNote != null) {
                DeletePage(
                    sent = shownNote.sent,
                    everywhere = store.mirrors,
                    onCancel = { back() },
                    onDelete = {
                        player?.pause()
                        // Refused while it is just being sent: then it is still in the list.
                        if (store.delete(shownNote.id)) PhoneErase.send(context)
                        pages = listOf(Page.Main, Page.Menu, Page.Recordings)
                    },
                )
            } else Unit
            Page.Main -> Box(
                modifier = Modifier.fillMaxSize()
                    // Swiping up (the page follows the finger) or a long press opens the menu, like on the reference recorder.
                    .pointerInput(Unit) {
                        val trigger = 40.dp.toPx()
                        val maxPull = 120.dp.toPx()
                        detectVerticalDragGestures(
                            onDragStart = { scope.launch { drag.stop() } },
                            onDragEnd = {
                                if (drag.value < -trigger) openMenu() else scope.launch { drag.animateTo(0f, spring(stiffness = Spring.StiffnessMedium)) }
                            },
                            onDragCancel = { scope.launch { drag.animateTo(0f, spring(stiffness = Spring.StiffnessMedium)) } },
                        ) { change, delta ->
                            change.consume()
                            // Only upwards; resistance grows with the distance.
                            val next = (drag.value + delta * 0.6f).coerceIn(-maxPull, 0f)
                            scope.launch { drag.snapTo(next) }
                        }
                    }
                    .combinedClickable(onClick = {}, onLongClick = { openMenu() })
                    .graphicsLayer {
                        translationY = drag.value
                        alpha = 1f + drag.value / (4f * 120.dp.toPx())
                    },
            ) {
                MainPage(state, hasPermission, onAllow, onRecord, onPause, onDiscard, onSave, onMenu = { openMenu() })
            }
        }
        if (page == Page.Main) {
            Render(Page.Main, behind = false)
        } else {
            // Swiping right goes back one screen (showing it underneath) instead of leaving the app.
            val previous = pages[pages.size - 2]
            SwipeToDismissBox(
                onDismissed = {
                    // Swiped away sideways: the player it uncovered is not covered again.
                    if (page == Page.Transcript) {
                        sheetTimeLeaving = true
                        slide.moveTo(0f)
                        scope.launch {
                            sheetTimeLeave.snapTo(1f)
                            sheetTimeLeave.animateTo(0f, tween(TIME_FADE_MS))
                            sheetTimeLeaving = false
                            sheetTimeLeave.snapTo(1f)
                        }
                    }
                    back()
                },
                backgroundKey = previous,
                contentKey = page,
            ) { isBackground ->
                CompositionLocalProvider(LocalTimeScroll provides if (isBackground) null else timeScroll) {
                    Render(if (isBackground) previous else page, behind = isBackground)
                }
            }
        }
    }
}

/**
 * Idle: big mic and "Ready to start". Recording: bin, big pause/resume, check, and the elapsed time below. At the bottom a
 * small sign that swiping up brings the menu; a tap on it opens the menu too.
 */
@Composable
private fun MainPage(
    state: RecordingState,
    hasPermission: Boolean,
    onAllow: () -> Unit,
    onRecord: () -> Unit,
    onPause: () -> Unit,
    onDiscard: () -> Unit,
    onSave: () -> Unit,
    onMenu: () -> Unit,
) {
    Box(Modifier.fillMaxSize()) {
        MainContent(state, hasPermission, onAllow, onRecord, onPause, onDiscard, onSave)
        // Paler while recording: the menu is still there, but the recording comes first.
        val hintAlpha by animateFloatAsState(if (state.recording) 0.55f else 1f, tween(TIME_FADE_MS), label = "menuHint")
        val label = stringResource(R.string.menu)
        Row(
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .size(width = 72.dp, height = 32.dp)
                .clip(CircleShape)
                .clickable(role = Role.Button, onClick = onMenu)
                .semantics { contentDescription = label }
                .graphicsLayer { alpha = hintAlpha },
            horizontalArrangement = Arrangement.Center,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(painterResource(R.drawable.ic_list), null, Modifier.size(14.dp), tint = MaterialTheme.colors.onSurfaceVariant)
            Icon(painterResource(R.drawable.ic_expand_less), null, Modifier.size(16.dp), tint = MaterialTheme.colors.onSurfaceVariant)
        }
    }
}

@Composable
private fun MainContent(
    state: RecordingState,
    hasPermission: Boolean,
    onAllow: () -> Unit,
    onRecord: () -> Unit,
    onPause: () -> Unit,
    onDiscard: () -> Unit,
    onSave: () -> Unit,
) {
    var elapsed by remember { mutableLongStateOf(0L) }
    var confirmDiscard by remember(state.recording) { mutableStateOf(false) }
    BackHandler(enabled = confirmDiscard) { confirmDiscard = false }
    LaunchedEffect(state.recording, state.paused) {
        while (state.recording) {
            elapsed = Recording.elapsedMs()
            if (state.paused) break
            delay(250)
        }
    }
    Column(
        modifier = Modifier.fillMaxSize().padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        if (!hasPermission) {
            Text(stringResource(R.string.mic_permission_needed), textAlign = TextAlign.Center)
            Chip(
                onClick = onAllow,
                label = { Text(stringResource(R.string.grant_permission)) },
                colors = ChipDefaults.primaryChipColors(),
            )
            return@Column
        }
        if (!state.recording) {
            RoundButton(R.drawable.ic_mic, R.string.record, 76, 40, onClick = onRecord)
            UnderButton(gap = 10) {
                Text(
                    text = stringResource(if (state.updating) R.string.update_running else if (state.failed) R.string.recording_failed else R.string.ready_to_start),
                    style = MaterialTheme.typography.title3,
                    textAlign = TextAlign.Center,
                )
            }
            return@Column
        }
        if (confirmDiscard) {
            Text(stringResource(R.string.discard_question), textAlign = TextAlign.Center)
            Spacer(Modifier.height(8.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                SideButton(R.drawable.ic_close, android.R.string.cancel) { confirmDiscard = false }
                SideButton(R.drawable.ic_delete_outline, R.string.discard, danger = true) { confirmDiscard = false; onDiscard() }
            }
            return@Column
        }
        // Wider than the column on a small watch: unbounded, or the big button would be pushed off the middle.
        Row(
            modifier = Modifier.wrapContentWidth(unbounded = true),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            // Colored like its neighbours; the bin turns red only where it asks to be confirmed.
            SideButton(R.drawable.ic_delete_outline, R.string.discard) { confirmDiscard = true }
            RoundButton(
                if (state.paused) R.drawable.ic_play else R.drawable.ic_pause,
                if (state.paused) R.string.resume else R.string.pause,
                76,
                40,
                quiet = true,
                pulse = !state.paused,
                onClick = onPause,
            )
            SideButton(R.drawable.ic_check, R.string.save, save = true, onClick = onSave)
        }
        UnderButton(gap = 8) {
            Text(formatElapsed(elapsed), style = MaterialTheme.typography.title2, color = TitleColor, textAlign = TextAlign.Center)
        }
    }
}

/**
 * What stands under the big button. It always takes the same room, whatever is in it, so that the button stays exactly where
 * it is when a recording starts: "Ready to start" and the elapsed time are not the same height.
 */
@Composable
private fun UnderButton(gap: Int, content: @Composable () -> Unit) {
    Column(
        modifier = Modifier.height(UNDER_BUTTON_DP.dp).wrapContentHeight(Alignment.Top, unbounded = true),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Spacer(Modifier.height(gap.dp))
        content()
    }
}

/** The corners of the square buttons in "Modern", as on the phone's recording screen. The tile draws the same ([TileArt]). */
internal const val SQUARE_CORNER = 0.29f

/**
 * The big button. It sinks a little when pressed. "Classic": a soft gradient disc with a light rim, a hairline ring around it and
 * a drop shadow. "Modern": a flat square with round corners, dark where it is [quiet] (pause and resume; saving has the color there).
 * [pulse] sends a ring outward in a slow loop (recording); idle the ring just rests.
 */
@Composable
private fun RoundButton(
    icon: Int,
    description: Int,
    size: Int,
    iconSize: Int,
    quiet: Boolean = false,
    pulse: Boolean = false,
    onClick: () -> Unit,
) {
    val look = LocalLook.current
    val colors = look.colors
    val primary = Color(colors.primary)
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val press by animateFloatAsState(if (pressed) 0.92f else 1f, tween(90), label = "press")
    val wave by rememberInfiniteTransition(label = "pulse").animateFloat(
        initialValue = 0f,
        targetValue = 1f,
        animationSpec = infiniteRepeatable(tween(1800, easing = LinearOutSlowInEasing)),
        label = "wave",
    )
    val box = size + 12
    val label = stringResource(description)
    Box(
        modifier = Modifier
            .size(box.dp)
            .clickable(interactionSource = interaction, indication = null, role = Role.Button, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.fillMaxSize()) {
            val c = center
            val r = size.dp.toPx() / 2 * press
            if (look.modern) {
                val corner = SQUARE_CORNER * 2 * r
                if (pulse) {
                    val ring = r + 4.dp.toPx() + 2.dp.toPx() * wave
                    drawSquare(primary.copy(alpha = 0.5f * (1f - wave)), ring, corner + ring - r, Stroke(2.dp.toPx() * (1f - wave) + 0.5.dp.toPx()))
                }
                drawSquare(if (!quiet) primary else Color(if (pressed) colors.buttonHigh else colors.tonal), r, corner)
                return@Canvas
            }
            // Resting hairline ring, 4 dp outside the disc.
            drawCircle(primary.copy(alpha = 0.35f), r + 4.dp.toPx(), c, style = Stroke(1.dp.toPx()))
            if (pulse) {
                drawCircle(primary.copy(alpha = 0.5f * (1f - wave)), r + 4.dp.toPx() + 2.dp.toPx() * wave, c, style = Stroke(2.dp.toPx() * (1f - wave) + 0.5.dp.toPx()))
            }
            // Shadow, then the disc, then the rim.
            drawCircle(
                Brush.radialGradient(listOf(Color(0x66000000), Color.Transparent), c + Offset(0f, 3.dp.toPx()), r + 5.dp.toPx()),
                r + 5.dp.toPx(),
                c + Offset(0f, 3.dp.toPx()),
            )
            drawCircle(Brush.verticalGradient(listOf(Color(colors.primaryHigh), primary, Color(colors.primaryLow)), c.y - r, c.y + r), r, c)
            val shine = Color(colors.primaryShine)
            drawCircle(
                Brush.verticalGradient(listOf(shine.copy(alpha = 0.667f), shine.copy(alpha = 0f), Color(0x33000000)), c.y - r, c.y + r),
                r - 0.75.dp.toPx(),
                c,
                style = Stroke(1.5.dp.toPx()),
            )
        }
        Icon(
            painter = painterResource(icon),
            contentDescription = null,
            modifier = Modifier.size((iconSize * press).dp),
            tint = Color(if (look.modern && quiet) colors.ink else colors.onPrimary),
        )
    }
}

/** A square with round corners around the middle, reaching [r] to each side. */
private fun DrawScope.drawSquare(color: Color, r: Float, corner: Float, style: DrawStyle = Fill) =
    drawRoundRect(color, center - Offset(r, r), Size(2 * r, 2 * r), CornerRadius(corner), style = style)

/** The small dark disc of "Classic": a fine rim and a soft shadow, which reaches a little beyond it. */
private fun DrawScope.drawDarkDisc(colors: LookColors, r: Float, pressed: Boolean, danger: Boolean = false) {
    drawCircle(Color(0x4D000000), r + 1.5.dp.toPx(), center + Offset(0f, 2.dp.toPx()))
    val fill = when {
        !pressed -> listOf(Color(colors.buttonHigh), Color(colors.buttonLow))
        danger -> listOf(Color(colors.dangerHigh), Color(colors.dangerLow))
        else -> listOf(Color(colors.pressedHigh), Color(colors.pressedLow))
    }
    drawCircle(Brush.verticalGradient(fill, center.y - r, center.y + r), r)
    val rim = if (pressed) 0.9f else if (danger) 0.5f else 0.4f
    drawCircle(Color(if (danger) colors.danger else colors.primary).copy(alpha = rim), r - 0.5.dp.toPx(), style = Stroke(1.dp.toPx()))
}

/**
 * The small buttons beside the big one and under a question, made like the player's volume buttons; they sink a little when
 * pressed. "Classic": a dark disc with a fine rim ([drawDarkDisc]). "Modern": a flat square with round corners, in the primary color
 * for the one that keeps the recording ([save]). [danger] is for confirming that something is thrown away: in a quiet red.
 */
@Composable
private fun SideButton(icon: Int, description: Int, danger: Boolean = false, save: Boolean = false, onClick: () -> Unit) {
    val look = LocalLook.current
    val colors = look.colors
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val press by animateFloatAsState(if (pressed) 0.92f else 1f, tween(90), label = "press")
    val label = stringResource(description)
    Box(
        modifier = Modifier
            .requiredSize(36.dp)
            .clickable(interactionSource = interaction, indication = null, role = Role.Button, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) {
        // The shadow reaches a little beyond the 36 dp; nothing clips it.
        Canvas(Modifier.fillMaxSize()) {
            val r = size.minDimension / 2 * press
            if (!look.modern) drawDarkDisc(colors, r, pressed, danger)
            else drawSquare(Color(if (save) colors.primary else if (pressed) colors.buttonHigh else colors.tonal), r, SQUARE_CORNER * 2 * r)
        }
        Icon(
            painter = painterResource(icon),
            contentDescription = null,
            modifier = Modifier.size(if (icon == R.drawable.ic_delete_outline) 20.dp else 22.dp),
            tint = Color(if (danger) colors.danger else if (!look.modern) colors.primaryText else if (save) colors.onPrimary else colors.ink),
        )
    }
}

/** The shape of a row. In "Modern" the rows of a group belong together: round outside, nearly square between them. */
@Composable
private fun rowShape(index: Int, count: Int): Shape {
    if (!Modern) return MaterialTheme.shapes.large
    val top = if (index == 0) 24.dp else 6.dp
    val bottom = if (index == count - 1) 24.dp else 6.dp
    return RoundedCornerShape(topStart = top, topEnd = top, bottomStart = bottom, bottomEnd = bottom)
}

/** The colors of a row; in "Modern" it is flat. */
@Composable
private fun rowColors(): ChipColors =
    if (!Modern) ChipDefaults.secondaryChipColors()
    else ChipDefaults.chipColors(
        backgroundColor = MaterialTheme.colors.surface,
        contentColor = MaterialTheme.colors.onSurface,
        secondaryContentColor = MaterialTheme.colors.onSurfaceVariant,
    )

@Composable
private fun toggleColors(): ToggleChipColors =
    if (!Modern) ToggleChipDefaults.toggleChipColors()
    else ToggleChipDefaults.toggleChipColors(
        checkedStartBackgroundColor = MaterialTheme.colors.surface,
        checkedEndBackgroundColor = MaterialTheme.colors.surface,
        uncheckedStartBackgroundColor = MaterialTheme.colors.surface,
        uncheckedEndBackgroundColor = MaterialTheme.colors.surface,
    )

/** Rows that belong together. */
@Composable
private fun RowGroup(content: @Composable ColumnScope.() -> Unit) = Column(
    modifier = Modifier.fillMaxWidth(),
    verticalArrangement = Arrangement.spacedBy(if (Modern) 2.dp else 4.dp),
    horizontalAlignment = Alignment.CenterHorizontally,
    content = content,
)

/** The visible area of the surrounding [WatchList], for [shrinkAtRim]. */
private val LocalViewport = compositionLocalOf<() -> LayoutCoordinates?> { { null } }

/** How long the time at the top takes to fade in or out. */
private const val TIME_FADE_MS = 180

/**
 * Lets the time at the top scroll away with the first row of [list] and keeps it away below that. Unlike `scrollAway`, a list
 * that has not been laid out yet counts as being at its top, so the time does not blink when the list opens.
 */
private fun Modifier.scrollsAwayWith(list: LazyListState): Modifier = graphicsLayer {
    val first = list.layoutInfo.visibleItemsInfo.firstOrNull { it.index == 0 }
    when {
        first != null -> translationY = minOf(first.offset, 0).toFloat()
        list.firstVisibleItemIndex > 0 -> alpha = 0f
    }
}

/** Where the page in front puts how the time scrolls away; null for a page that only shows through behind it. */
private val LocalTimeScroll = compositionLocalOf<MutableState<Modifier>?> { null }

/** Lets the time at the top scroll away with this page's list. */
@Composable
private fun TimeScrollsAway(scroll: Modifier) {
    val time = LocalTimeScroll.current
    DisposableEffect(time, scroll) {
        time?.value = scroll
        onDispose { if (time?.value === scroll) time.value = Modifier }
    }
}

/** Makes a row of a [WatchList] smaller towards the top and bottom, where the round screen gets narrow. */
@Composable
private fun Modifier.shrinkAtRim(): Modifier {
    val viewport = LocalViewport.current
    var distance by remember { mutableFloatStateOf(0f) }
    return onGloballyPositioned { row ->
        val list = viewport()?.takeIf { it.isAttached } ?: return@onGloballyPositioned
        val half = list.size.height / 2f
        distance = abs(list.localPositionOf(row, Offset(0f, row.size.height / 2f)).y - half) / half
    }.graphicsLayer {
        val scale = 1f - 0.3f * ((distance - 0.3f) / 0.7f).coerceIn(0f, 1f)
        scaleX = scale
        scaleY = scale
    }
}

/**
 * A list for the round screen: the rows sit centred as a group, and it scrolls by touch and with the crown or bezel when they
 * do not fit (larger font, small watch). Not a lazy list on purpose: every row is laid out in the first frame, so none
 * appears after the screen is already visible.
 */
@OptIn(ExperimentalWearFoundationApi::class)
@Composable
private fun WatchList(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    val scroll = rememberScrollState()
    val focus = rememberActiveFocusRequester()
    val viewport = remember { arrayOfNulls<LayoutCoordinates>(1) }
    TimeScrollsAway(remember(scroll) { Modifier.scrollAway(scroll) })
    CompositionLocalProvider(LocalViewport provides { viewport[0] }) {
        Column(
            modifier = modifier
                .fillMaxSize()
                .onPlaced { viewport[0] = it }
                .rotaryScrollable(RotaryScrollableDefaults.behavior(scroll), focus)
                .verticalScroll(scroll)
                .padding(horizontal = 14.dp, vertical = 24.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
            content = content,
        )
    }
}

/** What keeps the queued notes from being delivered, null when nothing is wrong. */
private fun sendProblem(status: SendStatus, notConfirmed: Boolean): Int? = when {
    notConfirmed -> R.string.status_no_confirmation
    status == SendStatus.PHONE_UNREACHABLE -> R.string.status_phone_unreachable
    status == SendStatus.FAILED -> R.string.status_send_failed
    else -> null
}

@Composable
private fun MenuPage(
    modifier: Modifier = Modifier,
    pending: Int,
    problem: Int?,
    hasRecordings: Boolean,
    onOpenOnPhone: () -> Unit,
    onRecordings: () -> Unit,
    onSettings: () -> Unit,
) {
    WatchList(modifier) {
        UpdateChip()
        val count = if (hasRecordings) 3 else 2
        RowGroup {
            Chip(
                onClick = onOpenOnPhone,
                modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                label = { Text(stringResource(R.string.open_on_phone)) },
                icon = { Icon(painterResource(R.drawable.ic_phone), null, tint = SecondaryText) },
                colors = rowColors(),
                shape = rowShape(0, count),
            )
            if (hasRecordings) {
                val waiting: (@Composable RowScope.() -> Unit)? = if (pending == 0) null else {
                    {
                        // Red says that sending is stuck; the list tells why.
                        Text(
                            stringResource(R.string.waiting_to_send, pending),
                            color = if (problem == null) Color.Unspecified else MaterialTheme.colors.error,
                        )
                    }
                }
                Chip(
                    onClick = onRecordings,
                    modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                    label = { Text(stringResource(R.string.recordings)) },
                    secondaryLabel = waiting,
                    icon = { Icon(painterResource(R.drawable.ic_list), null, tint = SecondaryText) },
                    colors = rowColors(),
                    shape = rowShape(1, count),
                )
            }
            Chip(
                onClick = onSettings,
                modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                label = { Text(stringResource(R.string.settings)) },
                icon = { Icon(painterResource(R.drawable.ic_settings), null, tint = SecondaryText) },
                colors = rowColors(),
                shape = rowShape(count - 1, count),
            )
        }
    }
}

/** Only there while a new version is on the watch and waits for the user, or could not be installed. */
@Composable
private fun UpdateChip() {
    val updates = WatchUpdate.get(LocalContext.current)
    val update by updates.state.collectAsStateWithLifecycle()
    val problem = update.stage == WatchUpdate.Stage.Failed || update.stage == WatchUpdate.Stage.Blocked
    if (update.stage == WatchUpdate.Stage.None) return
    Chip(
        onClick = { updates.install() },
        modifier = Modifier.fillMaxWidth().shrinkAtRim(),
        label = { Text(stringResource(R.string.update_to, update.version)) },
        secondaryLabel = {
            Text(
                stringResource(
                    when {
                        update.unsent -> R.string.update_unsent
                        update.stage == WatchUpdate.Stage.Installing -> R.string.update_running
                        update.stage == WatchUpdate.Stage.Blocked -> R.string.update_blocked
                        update.stage == WatchUpdate.Stage.Failed -> R.string.update_failed
                        else -> R.string.update_tap
                    },
                ),
                color = if (problem || update.unsent) MaterialTheme.colors.error else Color.Unspecified,
                maxLines = 3,
            )
        },
        icon = { Icon(painterResource(R.drawable.ic_update), null, tint = SecondaryText) },
        colors = rowColors(),
        shape = rowShape(0, 1),
    )
}

/**
 * The recordings on the watch: queued ones first, then the copies of sent ones. A lazy list, unlike [WatchList]: with "Delete
 * after sync" off there can be hundreds.
 */
@OptIn(ExperimentalWearFoundationApi::class)
@Composable
private fun RecordingsPage(
    list: LazyListState,
    notes: List<WatchNote>,
    sending: String?,
    pending: Int,
    sendStatus: SendStatus,
    problem: Int?,
    onSendNow: () -> Unit,
    onOpen: (WatchNote) -> Unit,
    onDelete: (WatchNote) -> Unit,
) {
    val focus = rememberActiveFocusRequester()
    val modern = Modern
    val viewport = remember { arrayOfNulls<LayoutCoordinates>(1) }
    CompositionLocalProvider(LocalViewport provides { viewport[0] }) {
        LazyColumn(
            state = list,
            modifier = Modifier
                .fillMaxSize()
                .onPlaced { viewport[0] = it }
                .rotaryScrollable(RotaryScrollableDefaults.behavior(list), focus),
            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 28.dp),
            verticalArrangement = Arrangement.spacedBy(if (modern) 2.dp else 4.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            item(key = "title") {
                Text(stringResource(R.string.recordings), style = MaterialTheme.typography.title3, color = TitleColor, textAlign = TextAlign.Center)
            }
            if (pending > 0) {
                item(key = "send") {
                    Chip(
                        onClick = onSendNow,
                        modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                        label = { Text(stringResource(R.string.send_now)) },
                        secondaryLabel = {
                            Text(
                                when {
                                    problem != null -> stringResource(problem)
                                    sendStatus == SendStatus.IDLE -> stringResource(R.string.waiting_to_send, pending)
                                    else -> stringResource(R.string.sending)
                                },
                                color = if (problem == null) Color.Unspecified else MaterialTheme.colors.error,
                            )
                        },
                        colors = rowColors(),
                        shape = rowShape(0, 1),
                    )
                }
            }
            val today = LocalDate.now()
            val firstDay = WeekFields.of(Locale.getDefault()).firstDayOfWeek
            val groups = notes.groupBy { noteGroup(it.startedAt.atZoneSameInstant(ZoneId.systemDefault()).toLocalDate(), today, firstDay) }
            groups.forEach { (group, inGroup) ->
                item(key = group.name) {
                    Text(
                        stringResource(group.title),
                        modifier = Modifier.fillMaxWidth().shrinkAtRim().padding(start = 14.dp, top = if (modern) 8.dp else 2.dp, bottom = if (modern) 2.dp else 0.dp),
                        style = MaterialTheme.typography.caption1,
                        color = SecondaryText,
                    )
                }
                itemsIndexed(inGroup, key = { _, note -> note.id }) { index, note ->
                    // Rows that arrive or leave (a first "Full sync" brings many) fade and make room instead of jumping.
                    NoteRow(
                        note, today, rowShape(index, inGroup.size), canDelete = sending != note.id, modifier = Modifier.animateItem(),
                        onOpen = { onOpen(note) }, onDelete = { onDelete(note) },
                    )
                }
            }
        }
    }
}

/** One recording: tapping it opens the player; the bin has the right end of the row to itself, over the full height. */
@Composable
private fun NoteRow(
    note: WatchNote,
    today: LocalDate,
    shape: Shape,
    canDelete: Boolean,
    modifier: Modifier = Modifier,
    onOpen: () -> Unit,
    onDelete: () -> Unit,
) {
    val context = LocalContext.current
    val deleteLabel = stringResource(R.string.delete) + ", " + note.title.ifEmpty { noteLabel(context, note.startedAt) }
    Row(
        modifier = modifier
            .fillMaxWidth()
            .shrinkAtRim()
            .heightIn(min = 52.dp)
            .height(IntrinsicSize.Min)
            .clip(shape)
            .background(MaterialTheme.colors.surface),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(
            modifier = Modifier
                .weight(1f)
                .fillMaxHeight()
                .clickable(role = Role.Button, onClick = onOpen)
                .padding(start = 14.dp, top = 6.dp, bottom = 6.dp),
            verticalArrangement = Arrangement.Center,
        ) {
            Text(
                note.title.ifEmpty { stringResource(R.string.untitled) },
                style = MaterialTheme.typography.button,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
            )
            val color = if (note.sent) MaterialTheme.colors.onSurfaceVariant else SecondaryText
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(3.dp)) {
                // Without its audio ("Full sync") the recording is on the phone: the audio comes when it is played.
                Icon(
                    painterResource(if (!note.sent) R.drawable.ic_waiting else if (note.hasAudio) R.drawable.ic_check else R.drawable.ic_phone),
                    contentDescription = stringResource(if (!note.sent) R.string.status_waiting else if (note.hasAudio) R.string.status_sent else R.string.status_on_phone),
                    modifier = Modifier.size(13.dp),
                    tint = color,
                )
                Text(
                    rowTime(context, note.startedAt, today) + " · " + formatLength(note.durationMs),
                    style = MaterialTheme.typography.caption2,
                    color = color,
                    maxLines = 1,
                )
            }
        }
        // Starred in the phone app: protected. The star stands where the bin would be and nothing there can be tapped. The two
        // fade into each other when a star is set or taken away, and the row keeps its shape.
        val badge = if (Modern) Color.Transparent else Color(LocalLook.current.colors.badge)
        val bin = if (Modern) MaterialTheme.colors.onSurfaceVariant else Ink
        Box(
            modifier = Modifier
                .width(48.dp)
                .fillMaxHeight()
                .then(
                    if (note.starred) Modifier
                    else Modifier.clickable(enabled = canDelete, role = Role.Button, onClick = onDelete).semantics { contentDescription = deleteLabel },
                ),
            contentAlignment = Alignment.Center,
        ) {
            Crossfade(note.starred, animationSpec = tween(180), label = "star") { starred ->
                Box(Modifier.size(36.dp).then(if (starred) Modifier else Modifier.background(badge, CircleShape)), contentAlignment = Alignment.Center) {
                    if (starred) Star(20)
                    else Icon(
                        painterResource(R.drawable.ic_delete_outline),
                        contentDescription = null,
                        modifier = Modifier.size(20.dp),
                        tint = if (canDelete) bin else bin.copy(alpha = 0.38f),
                    )
                }
            }
        }
    }
}

/**
 * How much of a sheet that is pulled by the finger is in view: 0 = gone below the screen, 1 = in place. It follows the finger
 * ([moveBy]) and glides the rest of the way ([settle]). Main thread only.
 */
private class SheetSlide(private val scope: CoroutineScope) {
    var value by mutableFloatStateOf(0f)
        private set
    private var gliding: Job? = null

    fun moveTo(part: Float) {
        gliding?.cancel()
        value = part.coerceIn(0f, 1f)
    }

    fun moveBy(part: Float) = moveTo(value + part)

    /** Glides open or shut; [then] runs when it got there, not when a finger took over on the way. */
    fun settle(open: Boolean, then: () -> Unit = {}) {
        gliding?.cancel()
        gliding = scope.launch {
            animate(value, if (open) 1f else 0f, animationSpec = tween(260, easing = FastOutSlowInEasing)) { part, _ -> value = part }
            then()
        }
    }
}

/**
 * The player, and the transcript of its recording as a sheet that slides up over it. With [open] the transcript is the page
 * in front and touch and crown are its own; otherwise they are the player's, and the sheet waits below the screen.
 */
@Composable
private fun NoteWithTranscript(
    note: WatchNote,
    player: NotePlayer,
    fetch: AudioFetch,
    transcript: String,
    scroll: ScrollState,
    slide: SheetSlide,
    backdrop: Brush,
    open: Boolean,
    withSheet: Boolean,
    onOpen: () -> Unit,
    onClose: () -> Unit,
) {
    // Under a transcript that is in place there is no player: its ring would be drawn many times a second for nothing.
    val covered by remember(slide) { derivedStateOf { slide.value >= 1f } }
    Box(Modifier.fillMaxSize()) {
        if (!open || !covered) NotePage(note, player, fetch, slide, active = !open, onTranscript = onOpen)
        if (withSheet && (open || note.hasTranscript)) TranscriptSheet(note, transcript, scroll, slide, backdrop, active = open, onClose = onClose)
    }
}

/**
 * The player: quieter, play/pause, louder, the volume below, and a ring at the rim for the position. The crown changes the
 * volume too. With a transcript, swiping up (it follows the finger) or tapping the mark at the bottom opens it. Not [active]:
 * it only shows under the transcript that is being pulled down.
 */
@OptIn(ExperimentalWearFoundationApi::class)
@Composable
private fun NotePage(note: WatchNote, player: NotePlayer, fetch: AudioFetch, slide: SheetSlide, active: Boolean, onTranscript: () -> Unit) {
    val context = LocalContext.current
    val volume = remember { WatchVolume(context) }
    val focus = if (active) rememberActiveFocusRequester() else null
    val turned = remember { floatArrayOf(0f) }
    val ring = rememberRing(player, note.durationMs, fetching = fetch.running && !note.hasAudio, hasAudio = note.hasAudio)
    // Changes once a second at most, unlike the position it is made from.
    val elapsed by remember(player) {
        derivedStateOf { if (player.playing || player.positionMs > 0L) formatLength(player.positionMs) else null }
    }
    val hasTranscript = note.hasTranscript
    val openTranscript by rememberUpdatedState(onTranscript)
    // Only while the page is on screen: the sound goes on without it.
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(volume, lifecycle) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) {
                volume.refresh()
                delay(500)
            }
        }
    }
    Box(
        modifier = Modifier
            .fillMaxSize()
            .then(
                if (focus == null) Modifier else Modifier
                    .onRotaryScrollEvent { event ->
                        turned[0] += event.verticalScrollPixels
                        if (abs(turned[0]) >= VOLUME_STEP_PX) {
                            volume.step(louder = turned[0] > 0f)
                            turned[0] = 0f
                        }
                        true
                    }
                    .focusRequester(focus)
                    .focusable(),
            )
            .pointerInput(hasTranscript, active) {
                if (!hasTranscript || !active) return@pointerInput
                val tracker = VelocityTracker()
                val flick = FLICK.toPx()
                detectVerticalDragGestures(
                    onDragStart = {
                        tracker.resetTracking()
                        slide.moveBy(0f)   // caught on its way
                    },
                    onDragEnd = {
                        // A quick flick decides by its direction, a slow drag by how far the transcript has come.
                        val speed = tracker.calculateVelocity().y
                        val open = if (abs(speed) > flick) speed < 0f else slide.value > 0.3f
                        if (open) openTranscript() else slide.settle(open = false)
                    },
                    onDragCancel = { slide.settle(open = false) },
                ) { change, delta ->
                    tracker.addPosition(change.uptimeMillis, change.position)
                    change.consume()
                    slide.moveBy(-delta / size.height)
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        val comet = Secondary
        val cometTip = Color(LocalLook.current.colors.secondaryHigh)
        Canvas(Modifier.fillMaxSize().padding(4.dp)) {
            // While the audio is coming from the phone, a comet circles the rim and then becomes the position. Nothing around the
            // play button moves or grows, so it never touches the buttons beside it.
            ring.comet?.let {
                drawComet(it, comet, cometTip)
                return@Canvas
            }
            ring.leaving?.let { drawComet(it, comet, cometTip) }
            val part = (ring.position / note.durationMs.coerceAtLeast(1L)).coerceIn(0f, 1f)
            if (part > 0f) drawComet(RingArc(0f, part, 1f), comet, cometTip)
        }
        // Room for the transcript mark below.
        Column(Modifier.padding(bottom = if (hasTranscript) 12.dp else 0.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            PlayerTitle(note.title.ifEmpty { noteLabel(context, note.startedAt) }, note.starred)
            Spacer(Modifier.height(5.dp))
            // Everything a little smaller on watches smaller than the Pixel Watch, so that the buttons stay clear of the ring.
            val small = LocalConfiguration.current.screenWidthDp < 210
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(if (small) 2.dp else 6.dp),
            ) {
                VolumeButton(R.drawable.ic_volume_down, R.string.quieter, small, volume.state.canLower) { volume.step(louder = false) }
                RoundButton(
                    if (player.playing) R.drawable.ic_pause else R.drawable.ic_play,
                    if (player.playing) R.string.pause else R.string.play,
                    if (small) 58 else 68,
                    if (small) 30 else 34,
                    onClick = { if (note.hasAudio) player.toggle() else fetch.running = true },
                )
                VolumeButton(R.drawable.ic_volume_up, R.string.louder, small, volume.state.canRaise) { volume.step(louder = true) }
            }
            Spacer(Modifier.height(2.dp))
            val length = formatLength(note.durationMs)
            val waiting = fetch.running && !note.hasAudio
            val noPhone = fetch.failed && !note.hasAudio
            // One line at a time: the one that leaves fades out before the next fades in, always centred in the same room.
            // (Two lines of different width fading through each other stood side by side for a moment, and the narrower one
            // then jumped to the middle.) The running time just counts.
            val kind = if (waiting) 1 else if (noPhone) 2 else if (player.failed) 3 else 0
            var shownKind by remember { mutableStateOf(kind) }
            val statusAlpha = remember { Animatable(1f) }
            LaunchedEffect(kind) {
                if (shownKind != kind) {
                    statusAlpha.animateTo(0f, tween(120))
                    shownKind = kind
                }
                statusAlpha.animateTo(1f, tween(180))
            }
            Text(
                when (shownKind) {
                    1 -> stringResource(R.string.fetching_audio)
                    2 -> stringResource(R.string.fetch_failed)
                    3 -> stringResource(R.string.play_failed)
                    else -> elapsed?.let { "$it / $length" } ?: length
                },
                modifier = Modifier.fillMaxWidth().graphicsLayer { alpha = statusAlpha.value },
                style = MaterialTheme.typography.body2,
                color = if (shownKind >= 2) MaterialTheme.colors.error else Ink,
                textAlign = TextAlign.Center,
                maxLines = 1,
            )
            Spacer(Modifier.height(6.dp))
            VolumeBar(volume.state)
        }
        if (hasTranscript) {
            val label = stringResource(R.string.transcript)
            Row(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .size(width = 72.dp, height = 32.dp)
                    .clip(CircleShape)
                    .clickable(role = Role.Button, onClick = onTranscript)
                    .semantics { contentDescription = label },
                horizontalArrangement = Arrangement.Center,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(painterResource(R.drawable.ic_transcript), null, Modifier.size(14.dp), tint = MaterialTheme.colors.onSurfaceVariant)
                Icon(painterResource(R.drawable.ic_expand_more), null, Modifier.size(16.dp), tint = MaterialTheme.colors.onSurfaceVariant)
            }
        }
    }
}

/**
 * The title over the player: up to two lines, in smaller type when it does not fit in one. Measured before it is shown: the
 * player is put on screen anew each time it comes out from under the transcript, and a title that only then found out that it
 * is too long would show large for a frame.
 */
@Composable
private fun PlayerTitle(title: String, starred: Boolean = false) {
    val style = MaterialTheme.typography.title3
    val measurer = rememberTextMeasurer()
    val measured = LocalTextStyle.current.merge(style)
    // The star after the title takes its room from the title.
    val width = with(LocalDensity.current) { (LocalConfiguration.current.screenWidthDp.dp - 72.dp - (if (starred) 19.dp else 0.dp)).roundToPx() }
    var small by remember(title, width, measured) {
        mutableStateOf(measurer.measure(title, measured, constraints = Constraints(maxWidth = width.coerceAtLeast(0))).lineCount > 1)
    }
    Row(Modifier.padding(horizontal = 36.dp), verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.Center) {
        Text(
            title,
            modifier = Modifier.weight(1f, fill = false),
            style = if (small) style.copy(fontSize = 13.sp, lineHeight = 16.sp) else style,
            color = TitleColor,
            textAlign = TextAlign.Center,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
            onTextLayout = { if (!small && it.lineCount > 1) small = true },
        )
        if (starred) Star(if (small) 12 else 15, Modifier.padding(start = 4.dp, bottom = if (small) 2.dp else 4.dp))
    }
}

/** The star of a recording that is starred in the phone app (protected from deletion, here too). */
@Composable
private fun Star(size: Int, modifier: Modifier = Modifier) {
    Icon(painterResource(R.drawable.ic_star), contentDescription = stringResource(R.string.starred), modifier = modifier.size(size.dp), tint = Secondary)
}

/** How fast a finger leaves the screen for a flick, which opens or shuts the transcript whatever the distance. */
private val FLICK = 300.dp

/**
 * For a sheet with a scrolling list: pulling down at the top moves the sheet with the finger, and letting go either shuts it
 * ([onClose]) or lets it glide back.
 */
@Composable
private fun rememberPullDown(slide: SheetSlide, onClose: () -> Unit): NestedScrollConnection {
    val close by rememberUpdatedState(onClose)
    val density = LocalDensity.current
    val height = with(density) { LocalConfiguration.current.screenHeightDp.dp.toPx() }
    val flick = with(density) { FLICK.toPx() }
    return remember(slide, height, flick) {
        object : NestedScrollConnection {
            // Pulled down a little and pushed up again: the sheet goes back into place before the list scrolls.
            override fun onPreScroll(available: Offset, source: NestedScrollSource): Offset {
                if (source != NestedScrollSource.UserInput || available.y >= 0f || slide.value >= 1f) return Offset.Zero
                slide.moveBy(-available.y / height)
                return Offset(0f, available.y)
            }

            // What the list does not take of a downward drag: it is at its top, and the sheet follows the finger.
            override fun onPostScroll(consumed: Offset, available: Offset, source: NestedScrollSource): Offset {
                if (source != NestedScrollSource.UserInput || available.y <= 0f) return Offset.Zero
                slide.moveBy(-available.y / height)
                return Offset(0f, available.y)
            }

            override suspend fun onPreFling(available: Velocity): Velocity {
                if (slide.value >= 1f) return Velocity.Zero
                val shut = if (abs(available.y) > flick) available.y > 0f else slide.value < 0.7f
                if (shut) close() else slide.settle(open = true)
                return available   // the list does not fly on from a pull on the sheet
            }
        }
    }
}

/**
 * A page that goes away downwards when its list is pulled at the top; [underneath] shows where it has made room. [content]
 * puts the given modifier on its list. Not [active], it is only looked at.
 */
@Composable
private fun PullDownToClose(
    slide: SheetSlide,
    backdrop: Brush,
    active: Boolean,
    onClose: () -> Unit,
    underneath: @Composable () -> Unit,
    content: @Composable (Modifier) -> Unit,
) {
    val pull = rememberPullDown(slide, onClose)
    val pulled by remember(slide) { derivedStateOf { slide.value < 1f } }
    Box(Modifier.fillMaxSize()) {
        if (active && pulled) Box(Modifier.fillMaxSize().clearAndSetSemantics { }) { underneath() }
        content(
            if (!active) Modifier
            else Modifier
                .graphicsLayer { translationY = (1f - slide.value) * size.height }
                // Its own background only while it covers something.
                .then(if (pulled) Modifier.background(backdrop) else Modifier)
                .nestedScroll(pull),
        )
    }
}

/**
 * The transcript of the open recording, on a background of its own so that it covers the player while it slides. In front
 * ([active]) it scrolls by touch and crown; swiping right goes back to the player, and so does pulling down at the top, where
 * it follows the finger. Not [active], it is only looked at: it waits below the screen or glides.
 */
@OptIn(ExperimentalWearFoundationApi::class)
@Composable
private fun TranscriptSheet(
    note: WatchNote,
    transcript: String,
    scroll: ScrollState,
    slide: SheetSlide,
    backdrop: Brush,
    active: Boolean,
    onClose: () -> Unit,
) {
    val pull = rememberPullDown(slide, onClose)
    val focus = if (active) rememberActiveFocusRequester() else null
    Box(
        modifier = Modifier
            .fillMaxSize()
            .graphicsLayer { translationY = (1f - slide.value) * size.height }
            .background(backdrop)
            // Out of sight or passing through, it is nothing to read out.
            .then(if (active) Modifier else Modifier.clearAndSetSemantics { }),
    ) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .then(
                    if (focus == null) Modifier
                    else Modifier.nestedScroll(pull).rotaryScrollable(RotaryScrollableDefaults.behavior(scroll), focus),
                )
                .verticalScroll(scroll, enabled = active)
                .padding(horizontal = 14.dp, vertical = 24.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            if (note.title.isNotEmpty()) {
                Text(note.title, style = MaterialTheme.typography.title3, color = TitleColor, textAlign = TextAlign.Center)
                Spacer(Modifier.height(4.dp))
            }
            Text(
                transcript,
                modifier = Modifier.padding(horizontal = 10.dp),
                style = MaterialTheme.typography.body2,
                textAlign = TextAlign.Center,
            )
        }
    }
}

/**
 * A button beside the play button, made like [SideButton]. A tap is one step, holding goes on. The step comes
 * on release, because a swipe back may begin on the button. The touch area is larger than the disc.
 */
@Composable
private fun VolumeButton(icon: Int, description: Int, small: Boolean, enabled: Boolean, onStep: () -> Unit) {
    val step by rememberUpdatedState(onStep)
    var touched by remember { mutableStateOf(false) }
    val pressed = touched && enabled
    val press by animateFloatAsState(if (pressed) 0.92f else 1f, tween(90), label = "press")
    val label = stringResource(description)
    val disc = if (small) 34 else 40
    val look = LocalLook.current
    Box(
        modifier = Modifier
            .size(width = (disc + 12).dp, height = 64.dp)
            .pointerInput(Unit) {
                detectTapGestures(onPress = {
                    touched = true
                    try {
                        coroutineScope {
                            var held = false
                            val repeat = launch {
                                delay(450)
                                held = true
                                while (true) {
                                    step()
                                    delay(120)
                                }
                            }
                            val released = tryAwaitRelease()
                            repeat.cancel()
                            if (released && !held) step()
                        }
                    } finally {
                        touched = false
                    }
                })
            }
            .semantics {
                role = Role.Button
                contentDescription = label
                if (!enabled) disabled()
                onClick { step(); true }
            }
            .graphicsLayer { alpha = if (enabled) 1f else 0.38f },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.size((disc + 6).dp)) {
            val r = disc.dp.toPx() / 2 * press
            if (look.modern) drawSquare(Color(if (pressed) look.colors.buttonHigh else look.colors.tonal), r, SQUARE_CORNER * 2 * r)
            else drawDarkDisc(look.colors, r, pressed)
        }
        Icon(painterResource(icon), contentDescription = null, modifier = Modifier.size(22.dp), tint = Color(if (look.modern) look.colors.ink else look.colors.primaryText))
    }
}

/** The current volume, always visible. Its icon tells where the sound goes: speaker, Bluetooth, or nowhere (muted). */
@Composable
private fun VolumeBar(volume: VolumeLevel) {
    val fraction by animateFloatAsState(volume.fraction, tween(120), label = "volume")
    val icon = when {
        volume.muted -> R.drawable.ic_volume_off
        volume.bluetooth -> R.drawable.ic_headphones
        else -> R.drawable.ic_volume_up
    }
    val label = stringResource(R.string.volume)
    val look = LocalLook.current
    val colors = look.colors
    val bar = if (look.modern) listOf(Secondary, Secondary) else listOf(Color(colors.secondaryLow), Color(colors.secondaryHigh))
    Row(
        modifier = Modifier.clearAndSetSemantics {
            contentDescription = label
            progressBarRangeInfo = ProgressBarRangeInfo(volume.fraction, 0f..1f)
        },
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Icon(
            painterResource(icon),
            contentDescription = null,
            modifier = Modifier.size(16.dp),
            tint = if (volume.muted) MaterialTheme.colors.onSurfaceVariant else SecondaryText,
        )
        Box(Modifier.size(width = 72.dp, height = 5.dp).clip(CircleShape).background(Color(colors.buttonHigh))) {
            Box(Modifier.fillMaxHeight().fillMaxWidth(fraction).background(Brush.horizontalGradient(bar), CircleShape))
        }
    }
}

/**
 * Asks before deleting. A queued recording exists nowhere else, which is said clearly; of a sent one only the copy goes,
 * unless "Full sync" is on ([everywhere]): then the phone app deletes it too, and the question says so.
 */
@Composable
private fun DeletePage(sent: Boolean, everywhere: Boolean, onCancel: () -> Unit, onDelete: () -> Unit) {
    val all = sent && everywhere
    Column(
        modifier = Modifier.fillMaxSize().padding(horizontal = 22.dp),
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(
            stringResource(if (all) R.string.delete_everywhere_question else if (sent) R.string.delete_sent_question else R.string.delete_waiting_question),
            style = MaterialTheme.typography.title3,
            color = TitleColor,
            textAlign = TextAlign.Center,
        )
        Spacer(Modifier.height(8.dp))
        if (!sent) {
            Text(
                stringResource(R.string.delete_waiting_warning),
                style = MaterialTheme.typography.body2,
                color = MaterialTheme.colors.error,
                textAlign = TextAlign.Center,
            )
        }
        Text(
            stringResource(if (all) R.string.delete_everywhere_text else if (sent) R.string.delete_sent_text else R.string.delete_waiting_text),
            style = MaterialTheme.typography.body2,
            textAlign = TextAlign.Center,
        )
        Spacer(Modifier.height(14.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            SideButton(R.drawable.ic_close, android.R.string.cancel, onClick = onCancel)
            SideButton(R.drawable.ic_delete_outline, R.string.delete, danger = true, onClick = onDelete)
        }
    }
}

@Composable
private fun SettingsPage(onKeepDays: () -> Unit, onFullSyncOff: (withDelete: Boolean) -> Unit) {
    val context = LocalContext.current
    val settings = remember { WatchSettings.get(context) }
    val autoSync by settings.autoSync.collectAsStateWithLifecycle()
    val deleteAfterSync by settings.deleteAfterSync.collectAsStateWithLifecycle()
    val keepDays by settings.keepDays.collectAsStateWithLifecycle()
    val fullSync by settings.fullSync.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    WatchList {
        Text(stringResource(R.string.settings), style = MaterialTheme.typography.title3, color = TitleColor, textAlign = TextAlign.Center)
        val count = if (deleteAfterSync) 3 else 4
        RowGroup {
            ToggleChip(
                checked = autoSync,
                onCheckedChange = {
                    settings.setAutoSync(it)
                    if (it) SendWorker.sendWaiting(context)
                },
                modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                label = { Text(stringResource(R.string.auto_sync)) },
                toggleControl = { Icon(ToggleChipDefaults.switchIcon(autoSync), null) },
                colors = toggleColors(),
                shape = rowShape(0, count),
            )
            ToggleChip(
                checked = deleteAfterSync,
                onCheckedChange = {
                    // Switching it on ends "Full sync" too: the same question first, as when that is switched off itself.
                    if (it && fullSync) onFullSyncOff(true) else {
                        settings.setDeleteAfterSync(it)
                        PhoneErase.send(context)   // says something only when "Full sync" starts or ends with it
                        scope.launch(Dispatchers.IO) { NoteStore.get(context).tidy() }
                    }
                },
                modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                label = { Text(stringResource(R.string.delete_after_sync)) },
                toggleControl = { Icon(ToggleChipDefaults.switchIcon(deleteAfterSync), null) },
                colors = toggleColors(),
                shape = rowShape(1, count),
            )
            // Only to choose while sent recordings stay on the watch: with "Delete after sync" there is nothing here to mirror.
            ToggleChip(
                checked = fullSync && !deleteAfterSync,
                onCheckedChange = {
                    // Switching it off asks first what should happen to the recordings on the watch.
                    if (!it) onFullSyncOff(false) else {
                        settings.setFullSync(true)
                        PhoneErase.send(context)
                    }
                },
                enabled = !deleteAfterSync,
                modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                label = { Text(stringResource(R.string.full_sync)) },
                secondaryLabel = { Text(stringResource(R.string.full_sync_note)) },
                toggleControl = { Icon(ToggleChipDefaults.switchIcon(fullSync && !deleteAfterSync), null) },
                colors = toggleColors(),
                shape = rowShape(2, count),
            )
            if (!deleteAfterSync) {
                Chip(
                    onClick = onKeepDays,
                    modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                    label = { Text(stringResource(R.string.delete_on_watch)) },
                    secondaryLabel = { Text(keepDaysLabel(keepDays)) },
                    colors = rowColors(),
                    shape = rowShape(3, count),
                )
            }
        }
    }
}

@Composable
private fun keepDaysLabel(days: Int): String =
    if (days == 0) stringResource(R.string.never) else pluralStringResource(R.plurals.after_days, days, days)

/** How long sent recordings stay on the watch. A new choice takes effect with the next housekeeping, not under the finger. */
@Composable
private fun KeepDaysPage() {
    val context = LocalContext.current
    val settings = remember { WatchSettings.get(context) }
    val keepDays by settings.keepDays.collectAsStateWithLifecycle()
    WatchList {
        Text(stringResource(R.string.delete_on_watch), style = MaterialTheme.typography.title3, color = TitleColor, textAlign = TextAlign.Center)
        Text(
            stringResource(R.string.delete_on_watch_hint),
            style = MaterialTheme.typography.caption2,
            color = MaterialTheme.colors.onSurfaceVariant,
            textAlign = TextAlign.Center,
        )
        RowGroup {
            WatchSettings.KEEP_DAYS.forEachIndexed { index, days ->
                ToggleChip(
                    checked = days == keepDays,
                    onCheckedChange = { settings.setKeepDays(days) },
                    modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                    label = { Text(keepDaysLabel(days)) },
                    toggleControl = { Icon(ToggleChipDefaults.radioIcon(days == keepDays), null) },
                    colors = toggleColors(),
                    shape = rowShape(index, WatchSettings.KEEP_DAYS.size),
                )
            }
        }
    }
}

/**
 * A comet at the rim: bright at the tip, fading out towards where it started. The gradient begins at 3 o'clock, so the drawing is
 * turned to begin at the comet's start. The start is cut straight (a round end would reach back into the bright end of the
 * gradient); the tip gets its round end as half a dot, which does not lie over the arc and so fades evenly with it.
 */
private fun DrawScope.drawComet(arc: RingArc, color: Color, bright: Color) {
    val width = 4.dp.toPx()
    val length = (arc.end - arc.start).coerceIn(0f, 1f)
    val comet = Brush.sweepGradient(
        0f to color.copy(alpha = 0f),
        0.35f * length to color.copy(alpha = 0.3f),
        0.75f * length to color.copy(alpha = 0.85f),
        length to bright,
    )
    rotate(360f * (arc.end - length) - 90f) {
        drawArc(comet, 0f, 360f * length, useCenter = false, alpha = arc.alpha, style = Stroke(width))
        val tip = 2.0 * PI * length
        val r = size.minDimension / 2
        val corner = center + Offset(r * cos(tip).toFloat() - width / 2, r * sin(tip).toFloat() - width / 2)
        drawArc(bright, 360f * length, 180f, useCenter = true, topLeft = corner, size = Size(width, width), alpha = arc.alpha)
    }
}

/** Fetching the audio of a recording that is listed without it ("Full sync"); main thread only. */
private class AudioFetch {
    var running by mutableStateOf(false)
    var failed by mutableStateOf(false)
}

/**
 * "Full sync" is being switched off: asks first, because the recordings leave the watch with it. The X changes nothing, as in
 * every question; the bin switches it off and removes them. The phone app keeps everything, and what was not sent yet stays.
 */
@Composable
private fun FullSyncOffPage(onCancel: () -> Unit, onRemove: () -> Unit) {
    Column(
        modifier = Modifier.fillMaxSize().padding(horizontal = 22.dp),
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(stringResource(R.string.full_sync_off_question), style = MaterialTheme.typography.title3, color = TitleColor, textAlign = TextAlign.Center)
        Spacer(Modifier.height(8.dp))
        Text(stringResource(R.string.full_sync_off_text), style = MaterialTheme.typography.body2, textAlign = TextAlign.Center)
        Spacer(Modifier.height(14.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            SideButton(R.drawable.ic_close, android.R.string.cancel, onClick = onCancel)
            SideButton(R.drawable.ic_delete_outline, R.string.remove_from_watch, danger = true, onClick = onRemove)
        }
    }
}

/** How long the phone gets to begin sending the audio that was asked for. */
private const val FETCH_START_MS = 20_000L

private fun formatElapsed(ms: Long): String {
    val s = ms / 1000
    return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "%02d:%02d".format(s / 60, s % 60)
}
