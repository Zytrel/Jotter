package app.jotter.wear

import android.Manifest
import android.content.pm.PackageManager
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.wear.compose.material.Button
import androidx.wear.compose.material.ButtonDefaults
import androidx.wear.compose.material.Chip
import androidx.wear.compose.material.ChipDefaults
import androidx.wear.compose.material.MaterialTheme
import androidx.wear.compose.material.Text
import kotlinx.coroutines.delay

class MainActivity : ComponentActivity() {
    private lateinit var recorder: VoiceRecorder

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val store = NoteStore.get(this)
        recorder = VoiceRecorder(this, store)
        SendWorker.enqueue(this)
        SendWorker.schedulePeriodic(this)
        setContent {
            MaterialTheme {
                Screen(recorder, store)
            }
        }
    }

    override fun onStop() {
        // Never lose a note when the screen goes off or the app is left.
        if (recorder.isRecording) {
            recorder.stop()
            SendWorker.enqueue(this, now = true)
        }
        super.onStop()
    }
}

@Composable
private fun Screen(recorder: VoiceRecorder, store: NoteStore) {
    val context = androidx.compose.ui.platform.LocalContext.current
    val pending by store.pendingCount.collectAsStateWithLifecycle()
    var recording by remember { mutableStateOf(recorder.isRecording) }
    var elapsed by remember { mutableLongStateOf(0L) }
    var failed by remember { mutableStateOf(false) }
    var hasPermission by remember {
        mutableStateOf(
            ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) ==
                PackageManager.PERMISSION_GRANTED,
        )
    }
    val permissionLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {
        hasPermission = it
    }

    LaunchedEffect(recording) {
        while (recording) {
            elapsed = recorder.elapsedMs()
            delay(250)
        }
    }

    Column(
        modifier = Modifier.fillMaxSize().padding(horizontal = 16.dp),
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        if (!hasPermission) {
            Text(stringResource(R.string.mic_permission_needed), textAlign = TextAlign.Center)
            Chip(
                onClick = { permissionLauncher.launch(Manifest.permission.RECORD_AUDIO) },
                label = { Text(stringResource(R.string.grant_permission)) },
                colors = ChipDefaults.primaryChipColors(),
            )
            return@Column
        }

        Text(
            text = when {
                recording -> stringResource(R.string.recording, formatElapsed(elapsed))
                failed -> stringResource(R.string.recording_failed)
                else -> stringResource(R.string.tap_to_record)
            },
            textAlign = TextAlign.Center,
        )
        Button(
            onClick = {
                if (recording) {
                    recording = false
                    recorder.stop()
                    SendWorker.enqueue(context, now = true)
                } else {
                    failed = !recorder.start()
                    recording = recorder.isRecording
                }
            },
            modifier = Modifier.padding(vertical = 8.dp).size(ButtonDefaults.LargeButtonSize),
            colors = ButtonDefaults.buttonColors(backgroundColor = if (recording) Color(0xFF424242) else Color(0xFFE53935)),
        ) {
            Text(stringResource(if (recording) R.string.stop else R.string.record))
        }
        if (pending > 0 && !recording) {
            Chip(
                onClick = { SendWorker.enqueue(context, now = true) },
                label = { Text(stringResource(R.string.waiting_to_send, pending)) },
                secondaryLabel = { Text(stringResource(R.string.send_now)) },
                colors = ChipDefaults.secondaryChipColors(),
            )
        } else if (!recording) {
            Text(stringResource(R.string.all_sent), textAlign = TextAlign.Center)
        }
    }
}

private fun formatElapsed(ms: Long): String {
    val s = ms / 1000
    return "%d:%02d".format(s / 60, s % 60)
}
