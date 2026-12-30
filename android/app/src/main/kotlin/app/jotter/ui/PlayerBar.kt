package app.jotter.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.RectangleShape
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.vector.ImageVector
import kotlin.math.abs
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.setProgress
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Forward5
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Replay5
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.foundation.layout.Spacer
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.jotter.R
import androidx.compose.foundation.shape.RoundedCornerShape
import app.jotter.audio.AudioPlayer
import app.jotter.core.WaveMotion
import app.jotter.core.Panes
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.ui.unit.Dp

/**
 * The player under a note: position, seek bar, 5 second skips, speed.
 * While [working] (the recording is being edited) the wave moves. In two rows on a phone, in one where there is room.
 */
@Composable
fun PlayerBar(player: AudioPlayer, working: Boolean = false) {
    val state by player.state.collectAsState()
    // The player lets go of the file while it is edited: the wave keeps the outline it had until the new one is there.
    val lastPeaks = remember { arrayOfNulls<FloatArray>(1) }
    state.peaks?.let { lastPeaks[0] = it }
    val loaded = state.key != null
    val speedLabel = stringResource(R.string.speed)
    val positionLabel = stringResource(R.string.position)
    var speedOpen by remember { mutableStateOf(false) }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    // The running time keeps one width, that of the widest digits in the shape of the total time: digits differ in width, and
    // the wave next to it would otherwise change its width with every second and twitch.
    val timeStyle = MaterialTheme.typography.bodySmall.copy(fontFeatureSettings = "tnum")
    val measurer = rememberTextMeasurer()
    val density = LocalDensity.current
    val total = formatDuration(state.durationMs.toLong())
    val timeWidth = remember(total.length, timeStyle, density) {
        with(density) { (0..9).maxOf { digit -> measurer.measure(total.replace(Regex("[0-9]"), digit.toString()), timeStyle).size.width }.toDp() }
    }
    val position = @Composable {
        Text(formatDuration(state.positionMs.toLong()), Modifier.width(timeWidth), style = timeStyle, color = SecondaryText, maxLines = 1, softWrap = false)
    }
    val length = @Composable {
        Text(total, Modifier.width(timeWidth), style = timeStyle, color = muted, maxLines = 1, softWrap = false, textAlign = TextAlign.End)
    }
    val wave: @Composable (Modifier) -> Unit = { place ->
        Waveform(
            peaks = state.peaks ?: if (working) lastPeaks[0] else null,
            progress = if (state.durationMs > 0) state.positionMs.toFloat() / state.durationMs else 0f,
            enabled = loaded,
            working = working,
            onSeek = { player.seekTo((it * state.durationMs).toInt()) },
            modifier = place.height(48.dp).padding(horizontal = 12.dp).semantics { contentDescription = positionLabel },
        )
    }
    val speed = @Composable {
        TextButton(onClick = { speedOpen = true }, enabled = loaded, modifier = Modifier.semantics { contentDescription = speedLabel }) {
            Text(speedText(state.speed))
        }
        DropdownMenu(expanded = speedOpen, onDismissRequest = { speedOpen = false }) {
            AudioPlayer.SPEEDS.forEach { option ->
                DropdownMenuItem(
                    text = { Text(speedText(option)) },
                    trailingIcon = { if (option == state.speed) Icon(Icons.Filled.Check, null) },
                    onClick = { speedOpen = false; player.setSpeed(option) },
                )
            }
        }
    }
    val skip: @Composable (ImageVector, String, Int) -> Unit = { icon, description, ms ->
        // Modern: the same grey as the icons at the top of the note.
        if (ModernLook) IconButton(onClick = { player.skip(ms) }, enabled = loaded, colors = IconButtonDefaults.iconButtonColors(contentColor = muted)) { Icon(icon, description) }
        else SideButton(icon, description, 44.dp, loaded) { player.skip(ms) }
    }
    val back = @Composable { skip(Icons.Filled.Replay5, stringResource(R.string.back_5), -5000) }
    val forward = @Composable { skip(Icons.Filled.Forward5, stringResource(R.string.forward_5), 5000) }
    // Same button as for recording; the ring pulses only while sound plays (no frames are drawn in the background).
    val play: @Composable (Dp) -> Unit = { size ->
        BigButton(
            icon = if (state.playing) Icons.Filled.Pause else Icons.Filled.PlayArrow,
            description = stringResource(if (state.playing) R.string.pause else R.string.play),
            onClick = { player.toggle() },
            size = size,
            pulse = state.playing,
            enabled = loaded,
        )
    }
    Surface(color = MaterialTheme.colorScheme.surfaceContainer, shape = if (ModernLook) RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp) else RectangleShape) {
        BoxWithConstraints(Modifier.fillMaxWidth().navigationBarsPadding()) {
            if (maxWidth >= Panes.PLAYER_ROW_FROM.dp) {
                // Wide enough (tablet): everything in one row, as in the Windows app.
                Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    back()
                    play(56.dp)
                    forward()
                    Spacer(Modifier.width(12.dp))
                    position()
                    wave(Modifier.weight(1f))
                    length()
                    Spacer(Modifier.width(4.dp))
                    Box { speed() }
                }
            } else {
                Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp).padding(top = 6.dp, bottom = 14.dp)) {
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        position()
                        wave(Modifier.weight(1f))
                        length()
                    }
                    Row(Modifier.fillMaxWidth().padding(top = 4.dp), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.width(64.dp)) { speed() }
                        back()
                        play(64.dp)
                        forward()
                        Spacer(Modifier.width(64.dp))
                    }
                }
            }
        }
    }
}

/** How much of [Secondary] lies behind the bars where nobody speaks; the same as in the Windows app. */
private const val PAUSE_BAND = 0.15f

private fun speedText(speed: Float) = speed.toString().removeSuffix(".0") + "x"

/**
 * Bars of the recording's loudness, tinted by it: quiet bars graphite, loud ones warm; the played part runs from a dim to
 * the full color. Tap or drag to seek. Same look as the desktop player.
 */
@Composable
internal fun Waveform(peaks: FloatArray?, progress: Float, enabled: Boolean, onSeek: (Float) -> Unit, modifier: Modifier = Modifier, working: Boolean = false) {
    val played = Secondary
    val playedQuiet = SecondaryQuiet
    val wave = Wave
    val waveLoud = WaveLoud
    val seek by rememberUpdatedState(onSeek)
    val active by rememberUpdatedState(enabled)
    // Bars grow from the flat placeholder to their height once the outline is decoded, instead of jumping.
    val grow = remember(peaks) { Animatable(0f) }
    LaunchedEffect(peaks) { if (peaks != null) grow.animateTo(1f, tween(durationMillis = 600, easing = FastOutSlowInEasing)) }
    // While the recording is edited a wave runs through the bars; it fades in and out. Its values are read while drawing only,
    // so the movement redraws the canvas and nothing else.
    val ripple = animateFloatAsState(if (working) 1f else 0f, tween(WaveMotion.FADE_MS), label = "ripple")
    val fading by remember { derivedStateOf { ripple.value > 0f } }
    val phase = if (working || fading) {
        rememberInfiniteTransition(label = "wave")
            .animateFloat(0f, 1f, infiniteRepeatable(tween(WaveMotion.PERIOD_MS, easing = LinearEasing)), label = "phase")
    } else null
    Canvas(
        modifier
            .semantics {
                progressBarRangeInfo = ProgressBarRangeInfo(progress, 0f..1f)
                if (enabled) setProgress { seek(it.coerceIn(0f, 1f)); true }
            }
            .pointerInput(Unit) { detectTapGestures { if (active) seek((it.x / size.width).coerceIn(0f, 1f)) } }
            .pointerInput(Unit) {
                detectHorizontalDragGestures { change, _ ->
                    if (active) { change.consume(); seek((change.position.x / size.width).coerceIn(0f, 1f)) }
                }
            }
            .waveFade(used = 0.85f),
    ) {
        val step = 4.dp.toPx()
        val gap = 1.5.dp.toPx()
        val bars = (size.width / step).toInt().coerceAtLeast(1)
        val barWidth = size.width / bars - gap
        val radius = CornerRadius(1.5.dp.toPx())
        val g = grow.value
        val moving = ripple.value
        val at = phase?.value ?: 0f
        // A band behind the bars where nobody speaks.
        val paused = BooleanArray(bars) { i ->
            peaks != null && peaks.isNotEmpty() && peaks[((i + 0.5f) * peaks.size / bars).toInt().coerceIn(0, peaks.size - 1)] < 0f
        }
        var start = 0
        while (start < bars) {
            if (!paused[start]) { start++; continue }
            var end = start
            while (end < bars && paused[end]) end++
            drawRoundRect(
                color = played, alpha = PAUSE_BAND * g,
                topLeft = Offset(start * (barWidth + gap), size.height * 0.2f),
                size = Size((end - start) * (barWidth + gap) - gap, size.height * 0.6f),
                cornerRadius = CornerRadius(4.dp.toPx()),
            )
            start = end
        }
        for (i in 0 until bars) {
            var level = 0.12f
            var loudness = 0f
            if (peaks != null && peaks.isNotEmpty()) {
                // Loudest slice that falls into this bar.
                val from = i * peaks.size / bars
                val to = maxOf(from + 1, (i + 1) * peaks.size / bars)
                var max = 0f
                for (k in from until minOf(to, peaks.size)) max = maxOf(max, abs(peaks[k]))
                level = 0.12f + (maxOf(0.06f, max) - 0.12f) * g
                loudness = max.coerceIn(0f, 1f) * g
            }
            // Loudest bars stay a little short of the edges instead of touching them.
            if (moving > 0f) level = WaveMotion.level(level, i, at, moving)
            val h = maxOf(3.dp.toPx(), level * size.height * 0.85f)
            drawRoundRect(
                color = if ((i + 0.5f) / bars <= progress) lerp(playedQuiet, played, loudness) else lerp(wave, waveLoud, loudness),
                topLeft = Offset(i * (barWidth + gap), (size.height - h) / 2),
                size = Size(barWidth, h),
                cornerRadius = radius,
            )
        }
    }
}
