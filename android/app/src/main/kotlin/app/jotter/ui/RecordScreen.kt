package app.jotter.ui

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Environment
import android.os.StatFs
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.core.RepeatMode
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.withStyle
import app.jotter.speech.LivePreview
import app.jotter.speech.LanguagePack
import app.jotter.speech.PreviewNotice
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import app.jotter.data.SettingsStore
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import app.jotter.R
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.OutlinedIconButton
import androidx.compose.foundation.BorderStroke
import androidx.compose.material.icons.filled.GraphicEq
import androidx.compose.ui.res.vectorResource
import androidx.compose.material3.Surface
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalView
import app.jotter.audio.AudioPlayer
import app.jotter.audio.Recorder
import app.jotter.audio.RecordWarning
import app.jotter.core.LiveWave
import app.jotter.core.NoteNaming
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import kotlin.math.ceil

/** Starts a recording; [denied] is true after the microphone permission was refused. */
class RecordStarter(val denied: Boolean, val start: () -> Unit)

/** Asks for the microphone (and, once, for notifications) before the first recording. */
@Composable
fun rememberRecordStarter(player: AudioPlayer): RecordStarter {
    val context = LocalContext.current
    var denied by rememberSaveable { mutableStateOf(false) }

    fun start() {
        player.pause()
        Recorder.failed.value = false
        Recorder.warning.value = null
        Recorder.start(context)
    }
    val permissions = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { granted ->
        denied = granted[Manifest.permission.RECORD_AUDIO] == false
        if (granted[Manifest.permission.RECORD_AUDIO] == true) start()
    }
    return RecordStarter(denied) {
        if (ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) {
            denied = false
            start()
        } else {
            // The notification permission only affects whether the running recording is shown.
            permissions.launch(
                if (Build.VERSION.SDK_INT >= 33) arrayOf(Manifest.permission.RECORD_AUDIO, Manifest.permission.POST_NOTIFICATIONS)
                else arrayOf(Manifest.permission.RECORD_AUDIO),
            )
        }
    }
}

/** The big button under the list: starts a recording, or leads back to the one that is running. */
@Composable
fun RecordButton(recording: Boolean, onClick: () -> Unit, modifier: Modifier = Modifier) {
    BigButton(
        icon = if (recording) Icons.Filled.GraphicEq else Icons.Filled.Mic,
        description = stringResource(if (recording) R.string.recording else R.string.start_recording),
        onClick = onClick,
        modifier = modifier,
        pulse = recording,
    )
}

/** What went wrong with a recording, if anything: stays until confirmed or the next recording starts. */
@Composable
fun RecordNotices(denied: Boolean, modifier: Modifier = Modifier) {
    val failed by Recorder.failed.collectAsState()
    val warning by Recorder.warning.collectAsState()
    if (!failed && !denied && warning == null) return
    Column(modifier) {
        if (failed || denied) {
            Text(
                stringResource(if (denied) R.string.mic_denied else R.string.record_failed),
                Modifier.fillMaxWidth().padding(bottom = 12.dp),
                color = MaterialTheme.colorScheme.error,
                textAlign = TextAlign.Center,
            )
        }
        warning?.let { w ->
            Row(Modifier.padding(bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(
                    stringResource(
                        when (w) {
                            RecordWarning.NoSound -> R.string.warning_no_sound
                            RecordWarning.TooShort -> R.string.warning_too_short
                            RecordWarning.Paused -> R.string.warning_call_paused
                        },
                    ),
                    Modifier.weight(1f),
                    color = MaterialTheme.colorScheme.error,
                )
                TextButton(onClick = { Recorder.warning.value = null }) { Text(stringResource(R.string.ok)) }
            }
        }
    }
}

/** The running recording: time, level, and discard / pause / save. */
@Composable
fun RecordScreen() {
    val context = LocalContext.current
    val view = LocalView.current
    val cards = ModernLook
    val state by Recorder.state.collectAsState()
    val warning by Recorder.warning.collectAsState()
    var confirmDiscard by remember { mutableStateOf(false) }
    var storageMinutes by remember { mutableLongStateOf(-1) }

    // Keeps the remaining time current, at the chosen bitrate.
    val bitRate = remember { SettingsStore(context).load().bitRate }
    LaunchedEffect(Unit) {
        while (true) {
            val free = StatFs(Environment.getDataDirectory().path).availableBytes
            storageMinutes = free / (bitRate / 8) / 60
            delay(1000)
        }
    }

    val startedAt = if (state.active) state.startedAt else System.currentTimeMillis()
    val name = NoteNaming.placeholderName(LocalDateTime.ofInstant(Instant.ofEpochMilli(startedAt), ZoneId.systemDefault()), emptyList())
    val muted = MaterialTheme.colorScheme.onSurfaceVariant

    // What is being said needs more room than the empty space it stands in.
    val preview by LivePreview.state.collectAsState()
    // On a tablet the time, the level and the buttons stay together in the middle instead of spreading over the whole pane.
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
    Column(Modifier.fillMaxHeight().widthIn(max = 520.dp).fillMaxWidth().padding(24.dp, if (cards) 0.dp else 24.dp, 24.dp, 24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        if (cards) Row(Modifier.fillMaxWidth().statusBarsPadding().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = { confirmDiscard = true }, enabled = state.active) { Icon(Icons.Filled.Close, stringResource(R.string.discard)) }
            Text(stringResource(R.string.record_title), Modifier.padding(start = 8.dp), style = MaterialTheme.typography.titleLarge)
        }
        Spacer(Modifier.weight(1f))
        Text(name, style = MaterialTheme.typography.bodyMedium, color = muted, textAlign = TextAlign.Center)
        Text(formatDuration(state.elapsedMs), Modifier.padding(top = 12.dp), style = MaterialTheme.typography.displayMedium.copy(fontFeatureSettings = "tnum"))   // digits of one width: the time does not wobble
        // Dot and word are centred under the time as one group.
        Row(Modifier.padding(top = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            RecordingDot(running = state.active && !state.paused)
            Spacer(Modifier.size(8.dp))
            Text(stringResource(if (state.paused) R.string.paused else R.string.recording), style = MaterialTheme.typography.bodyMedium, color = muted)
        }
        LivePreviewText(Modifier.weight(if (cards || preview != null) 2f else 1f).fillMaxWidth().padding(vertical = 16.dp).clip(RoundedCornerShape(20.dp)))
        RecordNotices(denied = false)
        Levels(state.levels, state.levelCount)
        if (storageMinutes >= 0) {
            Text(
                if (storageMinutes >= 120) stringResource(R.string.storage_left_hours, (storageMinutes / 60).toInt())
                else stringResource(R.string.storage_left_minutes, storageMinutes.toInt()),
                Modifier.padding(top = 16.dp),
                style = MaterialTheme.typography.bodySmall,
                color = muted,
            )
        }
        Row(
            Modifier.fillMaxWidth().padding(top = 28.dp, bottom = 16.dp),
            horizontalArrangement = Arrangement.SpaceEvenly,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (cards) SquareButton(
                if (state.paused) Icons.Filled.Mic else Icons.Filled.Pause,
                stringResource(if (state.paused) R.string.resume else R.string.pause),
                MaterialTheme.colorScheme.surfaceContainerHigh, MaterialTheme.colorScheme.onSurface, state.active,
            ) { view.tick(); Recorder.togglePause(context); if (warning == RecordWarning.Paused) Recorder.warning.value = null }
            else {
                RimButton(ImageVector.vectorResource(R.drawable.ic_delete_outline), stringResource(R.string.discard), state.active) { confirmDiscard = true }
                BigButton(
                    icon = if (state.paused) Icons.Filled.Mic else Icons.Filled.Pause,
                    description = stringResource(if (state.paused) R.string.resume else R.string.pause),
                    onClick = { Recorder.togglePause(context); if (warning == RecordWarning.Paused) Recorder.warning.value = null },
                    size = 80.dp,
                    pulse = state.active && !state.paused,
                    enabled = state.active,
                )
                RimButton(Icons.Filled.Check, stringResource(R.string.stop_recording), state.active) { Recorder.stop(context) }
            }
            if (cards) SquareButton(Icons.Filled.Check, stringResource(R.string.stop_recording), PrimaryFill, OnPrimaryFill, state.active) { view.tick(); Recorder.stop(context) }
        }
    }
    }

    if (confirmDiscard && state.active) {
        AlertDialog(
            onDismissRequest = { confirmDiscard = false },
            title = { Text(stringResource(R.string.discard)) },
            text = { Text(stringResource(R.string.discard_confirm)) },
            confirmButton = { TextButton(onClick = { confirmDiscard = false; Recorder.discard(context) }) { Text(stringResource(R.string.discard)) } },
            dismissButton = { TextButton(onClick = { confirmDiscard = false }) { Text(stringResource(R.string.cancel)) } },
        )
    }
}

/**
 * What is being said, while the live preview is on; it follows the newest words. Marked: where the speech model heard
 * something else than Android. A line below says why there is no text, or why it comes late.
 */
@Composable
private fun LivePreviewText(modifier: Modifier) {
    val shown by LivePreview.state.collectAsState()
    val parts = shown?.parts.orEmpty()
    val notice = shown?.notice
    val mark = Secondary.copy(alpha = 0.3f)
    val scroll = rememberScrollState()
    LaunchedEffect(parts, scroll.maxValue) { scroll.animateScrollTo(scroll.maxValue) }
    if (shown == null) { Box(modifier); return }
    Column(modifier.background(MaterialTheme.colorScheme.surfaceContainer).padding(16.dp), Arrangement.Bottom) {
        val text = buildAnnotatedString {
            for (part in parts) {
                val other = part.other
                if (other == null) append(part.text)
                else withStyle(SpanStyle(background = mark)) { append(if (part.text.isEmpty()) other else if (other.isEmpty()) part.text else "${part.text} / $other") }
                append(' ')
            }
        }
        if (parts.isNotEmpty()) Text(text, Modifier.weight(1f, fill = false).fillMaxWidth().verticalScroll(scroll), style = MaterialTheme.typography.bodyLarge, textAlign = TextAlign.Center)
        val pack by LanguagePack.pack.collectAsState()
        val offered = pack?.takeIf { shown?.packMissing == true && it.state != LanguagePack.State.Installed && it.state != LanguagePack.State.Unavailable }
        if (offered != null) LanguagePackLine(offered, Modifier.padding(top = if (parts.isEmpty()) 0.dp else 8.dp), centered = true)
        // Why there is no text is said by the line about the pack then.
        if (notice != null && !(offered != null && notice == PreviewNotice.NoRecognizer)) Text(
            stringResource(
                when (notice) {
                    PreviewNotice.Loading -> R.string.preview_loading
                    PreviewNotice.Listening -> R.string.preview_listening
                    PreviewNotice.Slow -> R.string.preview_slow
                    PreviewNotice.NoSound -> R.string.preview_no_sound
                    PreviewNotice.NoRecognizer -> R.string.preview_no_recognizer
                    PreviewNotice.ModelFailed -> R.string.preview_model_failed
                },
            ),
            Modifier.fillMaxWidth().padding(top = if (parts.isEmpty()) 0.dp else 8.dp),
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center,
        )
    }
}

/** The two big buttons under the level in the modern look. */
@Composable
private fun SquareButton(icon: ImageVector, description: String, color: Color, content: Color, enabled: Boolean, onClick: () -> Unit) {
    Surface(onClick = onClick, enabled = enabled, shape = RoundedCornerShape(28.dp), color = color, contentColor = content, modifier = Modifier.size(84.dp).alpha(if (enabled) 1f else 0.38f)) {
        Box(contentAlignment = Alignment.Center) { Icon(icon, description, Modifier.size(34.dp)) }
    }
}

/** The buttons beside the big one: a sign in a thin rim. */
@Composable
private fun RimButton(icon: ImageVector, description: String, enabled: Boolean, onClick: () -> Unit) {
    OutlinedIconButton(
        onClick = onClick,
        modifier = Modifier.size(56.dp).alpha(if (enabled) 1f else 0.38f),
        enabled = enabled,
        colors = IconButtonDefaults.outlinedIconButtonColors(contentColor = PrimaryText, disabledContentColor = PrimaryText),
        border = BorderStroke(1.dp, Primary),
    ) { Icon(icon, description) }
}

/** In color and breathing while the microphone is live, grey while paused. */
@Composable
private fun RecordingDot(running: Boolean) {
    val pulse = if (running) {
        rememberInfiniteTransition(label = "recording").animateFloat(
            initialValue = 1f,
            targetValue = 0.35f,
            animationSpec = infiniteRepeatable(tween(550), RepeatMode.Reverse),
            label = "dot",
        )
    } else null
    Box(Modifier.size(8.dp).alpha(pulse?.value ?: 1f).background(if (running) Secondary else Wave, CircleShape))
}

/**
 * The waveform of the running recording: bars like the player's, newest at the right, running to the left evenly
 * ([LiveWave]). Where nothing was recorded yet, the bars are low and grey. A frame redraws this canvas and nothing else;
 * while the bars stand still or the screen is off, there are no frames.
 */
@Composable
private fun Levels(levels: List<Float>, count: Int) {
    val heard by rememberUpdatedState(levels to count)
    val live = remember { LiveWave().apply { jump(count, levels, levels.size) } }
    var frame by remember { mutableIntStateOf(0) }
    var bars by remember { mutableIntStateOf(1) }
    LaunchedEffect(Unit) {
        while (true) {
            var last = withFrameNanos { it }
            do {
                val now = withFrameNanos { it }
                val moving = live.advance(heard.second, heard.first, bars, (now - last) / 1e9f)
                last = now
                frame++
            } while (moving)
            val seen = heard.second
            snapshotFlow { heard.second }.first { it != seen }
        }
    }
    val step = with(LocalDensity.current) { 4.dp.toPx() }
    val empty = Wave
    val quiet = SecondaryQuiet
    val loud = Secondary
    Canvas(Modifier.fillMaxWidth().height(64.dp).onSizeChanged { bars = ceil(it.width / step).toInt() }.waveFade(used = 0.85f)) {
        frame   // read here, so a new frame draws again
        val (shown, total) = heard
        val gap = 1.5.dp.toPx()
        val radius = CornerRadius(1.5.dp.toPx())
        val first = total - shown.size   // the number of the oldest level that is known
        var n = ceil(live.position).toInt() - 1
        while (true) {
            // Bar n has fully run in once the position is n + 1.
            val x = size.width - ((live.position - n) * step).toFloat() + gap / 2
            val middle = x + (step - gap) / 2
            if (middle <= 0f) break
            val part = LiveWave.atEnd(minOf(middle, size.width - middle) / step)
            val level = shown.getOrNull(n - first)
            val height = if (level != null) live.height(level) else LiveWave.LOWEST
            val h = maxOf(3.dp.toPx(), height * size.height * 0.85f) * part
            drawRoundRect(
                color = if (level != null) lerp(quiet, loud, height) else empty,
                topLeft = Offset(x, (size.height - h) / 2),
                size = Size(step - gap, h),
                cornerRadius = radius,
            )
            n--
        }
    }
}
