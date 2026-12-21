package app.jotter.ui

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Environment
import android.os.StatFs
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.core.RepeatMode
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
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.GraphicEq
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.platform.LocalContext
import app.jotter.data.SettingsStore
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import app.jotter.R
import app.jotter.audio.AudioPlayer
import app.jotter.audio.Recorder
import app.jotter.audio.RecordWarning
import app.jotter.core.NoteNaming
import kotlinx.coroutines.delay
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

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

/** The gold button under the list: starts a recording, or leads back to the one that is running. */
@Composable
fun RecordButton(recording: Boolean, onClick: () -> Unit, modifier: Modifier = Modifier) {
    FilledIconButton(onClick = onClick, modifier = modifier.size(72.dp), shape = CircleShape) {
        Icon(
            if (recording) Icons.Filled.GraphicEq else Icons.Filled.Mic,
            stringResource(if (recording) R.string.recording else R.string.start_recording),
            Modifier.size(32.dp),
        )
    }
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

    Column(Modifier.fillMaxSize().padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Spacer(Modifier.weight(1f))
        Text(name, style = MaterialTheme.typography.bodyMedium, color = muted, textAlign = TextAlign.Center)
        Text(formatDuration(state.elapsedMs), Modifier.padding(top = 12.dp), style = MaterialTheme.typography.displayMedium.copy(fontFeatureSettings = "tnum"))   // digits of one width: the time does not wobble
        Row(Modifier.padding(top = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            RecordingDot(running = state.active && !state.paused)
            Spacer(Modifier.size(8.dp))
            Text(stringResource(if (state.paused) R.string.paused else R.string.recording), style = MaterialTheme.typography.bodyMedium, color = muted)
        }
        Spacer(Modifier.weight(1f))
        RecordNotices(denied = false)
        Levels(state.levels)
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
            FilledTonalIconButton(onClick = { confirmDiscard = true }, Modifier.size(56.dp), enabled = state.active) {
                Icon(Icons.Filled.Close, stringResource(R.string.discard))
            }
            FilledIconButton(
                onClick = { Recorder.togglePause(context); if (warning == RecordWarning.Paused) Recorder.warning.value = null },
                modifier = Modifier.size(88.dp),
                enabled = state.active,
                shape = CircleShape,
            ) {
                Icon(
                    if (state.paused) Icons.Filled.Mic else Icons.Filled.Pause,
                    stringResource(if (state.paused) R.string.resume else R.string.pause),
                    Modifier.size(40.dp),
                )
            }
            FilledTonalIconButton(onClick = { Recorder.stop(context) }, Modifier.size(56.dp), enabled = state.active) {
                Icon(Icons.Filled.Check, stringResource(R.string.stop_recording))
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

/** Gold and breathing while the microphone is live, grey while paused. */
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
    Box(Modifier.size(8.dp).alpha(pulse?.value ?: 1f).background(if (running) Gold else Wave, CircleShape))
}

/** The microphone level of the last few seconds; a flat line while nothing is recorded. */
@Composable
private fun Levels(levels: List<Float>) {
    Canvas(Modifier.fillMaxWidth().height(64.dp)) {
        val middle = size.height / 2
        drawLine(Wave, Offset(0f, middle), Offset(size.width, middle), strokeWidth = 2.dp.toPx())
        val step = size.width / 60
        levels.forEachIndexed { i, level ->
            val x = size.width - (levels.size - i - 0.5f) * step
            val half = (level * middle).coerceAtLeast(1.dp.toPx())
            drawLine(Gold, Offset(x, middle - half), Offset(x, middle + half), strokeWidth = step * 0.6f, cap = StrokeCap.Round)
        }
    }
}
