package app.jotter.ui

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Environment
import android.os.StatFs
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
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
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import app.jotter.R
import app.jotter.audio.AudioPlayer
import app.jotter.audio.Recorder
import app.jotter.audio.RecordWarning
import app.jotter.core.NoteNaming
import app.jotter.data.JotterSettings
import kotlinx.coroutines.delay
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

private val RecordRed = Color(0xFFE5393A)

@Composable
fun RecordTab(player: AudioPlayer, settings: JotterSettings) {
    val context = LocalContext.current
    val state by Recorder.state.collectAsState()
    val failed by Recorder.failed.collectAsState()
    val warning by Recorder.warning.collectAsState()
    var denied by rememberSaveable { mutableStateOf(false) }
    var confirmDiscard by remember { mutableStateOf(false) }
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    var storageMinutes by remember { mutableLongStateOf(-1) }

    // Keeps the name preview and the remaining time current.
    LaunchedEffect(Unit) {
        while (true) {
            now = System.currentTimeMillis()
            val free = StatFs(Environment.getDataDirectory().path).availableBytes
            storageMinutes = free / (Recorder.BIT_RATE / 8) / 60
            delay(1000)
        }
    }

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
    fun startWithPermission() {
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

    val startedAt = if (state.active) state.startedAt else now
    val name = NoteNaming.placeholderName(LocalDateTime.ofInstant(Instant.ofEpochMilli(startedAt), ZoneId.systemDefault()), emptyList(), settings.alwaysCounter)
    val extension = if (settings.format == "ogg") "ogg" else "m4a"

    Column(Modifier.fillMaxSize().navigationBarsPadding().padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Spacer(Modifier.weight(1f))
        Text("$name.$extension", style = MaterialTheme.typography.titleLarge, textAlign = TextAlign.Center)
        Text(
            stringResource(if (!state.active) R.string.ready_to_start else if (state.paused) R.string.paused else R.string.recording),
            Modifier.padding(top = 8.dp),
            style = MaterialTheme.typography.titleMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        if (state.active) {
            Text(formatDuration(state.elapsedMs), Modifier.padding(top = 24.dp), style = MaterialTheme.typography.displayMedium)
        } else {
            Text(
                stringResource(R.string.title_follows),
                Modifier.padding(top = 8.dp),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                textAlign = TextAlign.Center,
            )
        }
        Spacer(Modifier.weight(1f))
        if (failed || denied) {
            Text(
                stringResource(if (denied) R.string.mic_denied else R.string.record_failed),
                Modifier.padding(bottom = 12.dp),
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
        Levels(state.levels)
        if (storageMinutes >= 0) {
            Text(
                if (storageMinutes >= 120) stringResource(R.string.storage_left_hours, (storageMinutes / 60).toInt())
                else stringResource(R.string.storage_left_minutes, storageMinutes.toInt()),
                Modifier.padding(top = 16.dp),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        Row(
            Modifier.fillMaxWidth().padding(top = 24.dp, bottom = 8.dp),
            horizontalArrangement = Arrangement.SpaceEvenly,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (state.active) {
                FilledTonalIconButton(onClick = { confirmDiscard = true }, Modifier.size(56.dp)) {
                    Icon(Icons.Filled.Close, stringResource(R.string.discard))
                }
            }
            FilledIconButton(
                onClick = { if (state.active) Recorder.stop(context) else startWithPermission() },
                modifier = Modifier.size(88.dp),
                shape = CircleShape,
                colors = IconButtonDefaults.filledIconButtonColors(containerColor = RecordRed, contentColor = Color.White),
            ) {
                Icon(
                    if (state.active) Icons.Filled.Stop else Icons.Filled.Mic,
                    stringResource(if (state.active) R.string.stop_recording else R.string.start_recording),
                    Modifier.size(40.dp),
                )
            }
            if (state.active) {
                FilledTonalIconButton(onClick = { Recorder.togglePause(context); if (warning == RecordWarning.Paused) Recorder.warning.value = null }, Modifier.size(56.dp)) {
                    Icon(
                        if (state.paused) Icons.Filled.PlayArrow else Icons.Filled.Pause,
                        stringResource(if (state.paused) R.string.resume else R.string.pause),
                    )
                }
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

/** The microphone level of the last few seconds; a flat line while nothing is recorded. */
@Composable
private fun Levels(levels: List<Float>) {
    val line = MaterialTheme.colorScheme.outlineVariant
    val bar = MaterialTheme.colorScheme.primary
    Canvas(Modifier.fillMaxWidth().height(64.dp)) {
        val middle = size.height / 2
        drawLine(line, Offset(0f, middle), Offset(size.width, middle), strokeWidth = 2.dp.toPx())
        val step = size.width / 60
        levels.forEachIndexed { i, level ->
            val x = size.width - (levels.size - i - 0.5f) * step
            val half = (level * middle).coerceAtLeast(1.dp.toPx())
            drawLine(bar, Offset(x, middle - half), Offset(x, middle + half), strokeWidth = step * 0.6f, cap = StrokeCap.Round)
        }
    }
}
