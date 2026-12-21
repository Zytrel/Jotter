package app.jotter.wear

import android.Manifest
import android.content.Intent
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
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.graphics.graphicsLayer
import kotlinx.coroutines.launch
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.wear.compose.material.Button
import androidx.wear.compose.material.ButtonDefaults
import androidx.wear.compose.material.Chip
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
import androidx.wear.compose.material.ToggleChipDefaults
import androidx.wear.compose.foundation.ExperimentalWearFoundationApi
import androidx.wear.compose.foundation.rememberActiveFocusRequester
import androidx.wear.compose.foundation.rotary.RotaryScrollableDefaults
import androidx.wear.compose.foundation.rotary.rotaryScrollable
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import kotlinx.coroutines.delay
import java.lang.ref.WeakReference

open class MainActivity : ComponentActivity() {
    /** Set by the tile; consumed once the activity is visible and may use the microphone. */
    private var recordRequested = false
    private var hasPermission by mutableStateOf(false)

    private val permissionLauncher =
        registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { refreshPermission() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // Tile and app list open two classes of this screen; only the newest stays. A destroyed one is left alone: after a
        // recreation it shares its window token with this instance.
        current?.get()?.takeIf { it !== this && !it.isDestroyed }?.finish()
        current = WeakReference(this)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        // A recreated activity or one reopened from the recents list must not start recording again.
        if (savedInstanceState == null && intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY == 0) {
            readIntent(intent)
        }
        val store = NoteStore.get(this)
        // Opening the app tries right away, even when an earlier retry is still waiting out its backoff.
        SendWorker.enqueue(this, now = true, force = false)
        SendWorker.schedulePeriodic(this)
        refreshPermission()
        setContent {
            MaterialTheme(colors = JotterColors, typography = JotterTypography) {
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
        if (!hasPermission && recordRequested) requestPermissions()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        readIntent(intent)
    }

    override fun onResume() {
        super.onResume()
        refreshPermission()
        if (recordRequested && hasPermission) {
            recordRequested = false
            RecorderService.start(this)
        }
    }

    private fun readIntent(intent: Intent) {
        if (intent.getBooleanExtra(EXTRA_RECORD, false)) recordRequested = true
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
        private var current: WeakReference<MainActivity>? = null
    }
}

/** [MainActivity] as the tile opens it: no splash icon, and the splash fades out. */
class TileStartActivity : MainActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= 31) {
            // Only what is on top fades; the recording starts underneath without waiting.
            splashScreen.setOnExitAnimationListener { splash ->
                splash.animate().alpha(0f).setDuration(150).withEndAction { splash.remove() }
            }
        }
    }
}

private enum class Page { Main, Menu, Settings }

// Jotter's graphite and gold, the same palette as the Android app and Jotter.App/Themes/Dark.xaml.
private val Gold = Color(0xFFE0B050)
private val GoldHigh = Color(0xFFF0CB7A)
private val GoldLow = Color(0xFFC4903A)
private val GoldText = Color(0xFFE6BC66)
private val Graphite = Color(0xFF1B1D20)
private val Raised = Color(0xFF2B2E32)
private val Ink = Color(0xFFECEAE4)

private val JotterColors = Colors(
    primary = Gold,
    primaryVariant = Gold,
    secondary = Gold,
    secondaryVariant = Gold,
    background = Color.Transparent,
    surface = Color(0xFF222427),
    error = Color(0xFFFF8A80),
    onPrimary = Graphite,
    onSecondary = Graphite,
    onBackground = Ink,
    onSurface = Ink,
    onSurfaceVariant = Color(0xFFA3A6AC),
    onError = Graphite,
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
    var page by remember { mutableStateOf(Page.Main) }
    val context = LocalContext.current
    val pending by store.pendingCount.collectAsStateWithLifecycle()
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
    // 1 = fully shown. The menu slides in from below after the swipe up; the main page follows the finger meanwhile.
    val menuEnter = remember { Animatable(1f) }
    val drag = remember { Animatable(0f) }
    fun openMenu() {
        scope.launch {
            menuEnter.snapTo(0f)
            page = Page.Menu
            drag.snapTo(0f)
            menuEnter.animateTo(1f, tween(220, easing = FastOutSlowInEasing))
        }
    }
    BackHandler(enabled = page != Page.Main) { page = if (page == Page.Settings) Page.Menu else Page.Main }

    // Graphite in the middle fading to black at the rim, so it blends into the watch's black bezel.
    val fade = remember { Brush.radialGradient(0.55f to Graphite, 1f to Color.Black) }
    Scaffold(modifier = Modifier.background(fade), timeText = { TimeText() }) {
        @Composable
        fun Render(p: Page) = when (p) {
            Page.Menu -> MenuPage(
                modifier = Modifier.graphicsLayer {
                    alpha = menuEnter.value
                    translationY = (1f - menuEnter.value) * 56.dp.toPx()
                },
                pending = pending,
                sendStatus = sendState.status,
                notConfirmed = notConfirmed,
                onOpenOnPhone = onOpenOnPhone,
                // A second tap while sending would stop the running pass and send its note again.
                onSendNow = { if (!NoteSender.isSending) SendWorker.enqueue(context, now = true, manual = true) },
                onSettings = { page = Page.Settings },
            )
            Page.Settings -> SettingsPage()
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
                MainPage(state, hasPermission, onAllow, onRecord, onPause, onDiscard, onSave)
            }
        }
        if (page == Page.Main) {
            Render(Page.Main)
        } else {
            // Swiping right goes back one screen (showing it underneath) instead of leaving the app.
            val previous = if (page == Page.Settings) Page.Menu else Page.Main
            SwipeToDismissBox(
                onDismissed = { page = previous },
                backgroundKey = previous,
                contentKey = page,
            ) { isBackground -> Render(if (isBackground) previous else page) }
        }
    }
}

/** Idle: big gold mic and "Ready to start". Recording: X, big pause/resume, check, and the elapsed time below. */
@Composable
private fun MainPage(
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
            Spacer(Modifier.height(10.dp))
            Text(
                text = stringResource(if (state.failed) R.string.recording_failed else R.string.ready_to_start),
                style = MaterialTheme.typography.title3,
                textAlign = TextAlign.Center,
            )
            return@Column
        }
        if (confirmDiscard) {
            Text(stringResource(R.string.discard_question), textAlign = TextAlign.Center)
            Spacer(Modifier.height(8.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                SideButton(R.drawable.ic_close, android.R.string.cancel) { confirmDiscard = false }
                SideButton(R.drawable.ic_check, R.string.discard) { confirmDiscard = false; onDiscard() }
            }
            return@Column
        }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            SideButton(R.drawable.ic_close, R.string.discard) { confirmDiscard = true }
            RoundButton(
                if (state.paused) R.drawable.ic_play else R.drawable.ic_pause,
                if (state.paused) R.string.resume else R.string.pause,
                76,
                40,
                pulse = !state.paused,
                onClick = onPause,
            )
            SideButton(R.drawable.ic_check, R.string.save, onSave)
        }
        Spacer(Modifier.height(8.dp))
        Text(formatElapsed(elapsed), style = MaterialTheme.typography.title2, color = GoldText, textAlign = TextAlign.Center)
    }
}

/**
 * The big gold button: a soft gradient disc with a light rim, a hairline ring around it and a drop shadow. It sinks a little
 * when pressed. [pulse] sends a ring outward in a slow loop (recording); idle the ring just rests.
 */
@Composable
private fun RoundButton(icon: Int, description: Int, size: Int, iconSize: Int, pulse: Boolean = false, onClick: () -> Unit) {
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
            // Resting hairline ring, 4 dp outside the disc.
            drawCircle(Gold.copy(alpha = 0.35f), r + 4.dp.toPx(), c, style = Stroke(1.dp.toPx()))
            if (pulse) {
                drawCircle(Gold.copy(alpha = 0.5f * (1f - wave)), r + 4.dp.toPx() + 2.dp.toPx() * wave, c, style = Stroke(2.dp.toPx() * (1f - wave) + 0.5.dp.toPx()))
            }
            // Shadow, then the disc, then the rim.
            drawCircle(
                Brush.radialGradient(listOf(Color(0x66000000), Color.Transparent), c + Offset(0f, 3.dp.toPx()), r + 5.dp.toPx()),
                r + 5.dp.toPx(),
                c + Offset(0f, 3.dp.toPx()),
            )
            drawCircle(Brush.verticalGradient(listOf(GoldHigh, Gold, GoldLow), c.y - r, c.y + r), r, c)
            drawCircle(
                Brush.verticalGradient(listOf(Color(0xAAFFF0C8), Color(0x00FFF0C8), Color(0x33000000)), c.y - r, c.y + r),
                r - 0.75.dp.toPx(),
                c,
                style = Stroke(1.5.dp.toPx()),
            )
        }
        Icon(
            painter = painterResource(icon),
            contentDescription = null,
            modifier = Modifier.size((iconSize * press).dp),
            tint = Graphite,
        )
    }
}

@Composable
private fun SideButton(icon: Int, description: Int, onClick: () -> Unit) {
    Button(
        onClick = onClick,
        modifier = Modifier.requiredSize(36.dp),
        colors = ButtonDefaults.buttonColors(backgroundColor = Raised),
    ) {
        Icon(
            painter = painterResource(icon),
            contentDescription = stringResource(description),
            modifier = Modifier.size(22.dp),
            tint = Ink,
        )
    }
}

/** The visible area of the surrounding [WatchList], for [shrinkAtRim]. */
private val LocalViewport = compositionLocalOf<() -> LayoutCoordinates?> { { null } }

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

@Composable
private fun MenuPage(modifier: Modifier = Modifier, pending: Int, sendStatus: SendStatus, notConfirmed: Boolean, onOpenOnPhone: () -> Unit, onSendNow: () -> Unit, onSettings: () -> Unit) {
    WatchList(modifier) {
        Chip(
            onClick = onOpenOnPhone,
            modifier = Modifier.fillMaxWidth().shrinkAtRim(),
            label = { Text(stringResource(R.string.open_on_phone)) },
            icon = { Icon(painterResource(R.drawable.ic_phone), null, tint = GoldText) },
            colors = ChipDefaults.secondaryChipColors(),
        )
        if (pending > 0) {
            Chip(
                onClick = onSendNow,
                modifier = Modifier.fillMaxWidth().shrinkAtRim(),
                label = { Text(stringResource(R.string.waiting_to_send, pending)) },
                secondaryLabel = {
                    val problem = when {
                        notConfirmed -> R.string.status_no_confirmation
                        sendStatus == SendStatus.PHONE_UNREACHABLE -> R.string.status_phone_unreachable
                        sendStatus == SendStatus.FAILED -> R.string.status_send_failed
                        else -> null
                    }
                    val idle = if (sendStatus == SendStatus.IDLE) R.string.send_now else R.string.sending
                    Text(
                        stringResource(problem ?: idle),
                        color = if (problem == null) Color.Unspecified else MaterialTheme.colors.error,
                    )
                },
                colors = ChipDefaults.secondaryChipColors(),
            )
        }
        Chip(
            onClick = onSettings,
            modifier = Modifier.fillMaxWidth().shrinkAtRim(),
            label = { Text(stringResource(R.string.settings)) },
            icon = { Icon(painterResource(R.drawable.ic_settings), null, tint = GoldText) },
            colors = ChipDefaults.secondaryChipColors(),
        )
    }
}

@Composable
private fun SettingsPage() {
    val context = LocalContext.current
    val settings = remember { WatchSettings.get(context) }
    val autoSync by settings.autoSync.collectAsStateWithLifecycle()
    val deleteAfterSync by settings.deleteAfterSync.collectAsStateWithLifecycle()
    WatchList {
        Text(stringResource(R.string.settings), style = MaterialTheme.typography.title3, color = GoldText, textAlign = TextAlign.Center)
        ToggleChip(
            checked = autoSync,
            onCheckedChange = {
                settings.setAutoSync(it)
                if (it) SendWorker.sendWaiting(context)
            },
            modifier = Modifier.fillMaxWidth().shrinkAtRim(),
            label = { Text(stringResource(R.string.auto_sync)) },
            toggleControl = { Icon(ToggleChipDefaults.switchIcon(autoSync), null) },
        )
        ToggleChip(
            checked = deleteAfterSync,
            onCheckedChange = settings::setDeleteAfterSync,
            modifier = Modifier.fillMaxWidth().shrinkAtRim(),
            label = { Text(stringResource(R.string.delete_after_sync)) },
            toggleControl = { Icon(ToggleChipDefaults.switchIcon(deleteAfterSync), null) },
        )
    }
}

private fun formatElapsed(ms: Long): String {
    val s = ms / 1000
    return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "%02d:%02d".format(s / 60, s % 60)
}
