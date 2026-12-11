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
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.CircleShape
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
import androidx.wear.compose.material.ChipDefaults
import androidx.wear.compose.material.Icon
import androidx.wear.compose.material.MaterialTheme
import androidx.wear.compose.material.Text
import kotlinx.coroutines.delay

class MainActivity : ComponentActivity() {
    /** Set by the tile; consumed once the activity is visible and may use the microphone. */
    private var recordRequested = false
    private var hasPermission by mutableStateOf(false)

    private val permissionLauncher =
        registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { refreshPermission() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        // A recreated activity or one reopened from the recents list must not start recording again.
        if (savedInstanceState == null && intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY == 0) {
            readIntent(intent)
        }
        val store = NoteStore.get(this)
        SendWorker.enqueue(this)
        SendWorker.schedulePeriodic(this)
        refreshPermission()
        setContent {
            MaterialTheme {
                Screen(
                    store = store,
                    hasPermission = hasPermission,
                    onAllow = ::requestPermissions,
                    onRecord = { RecorderService.start(this) },
                    onStopRecording = { Recording.stop(this) },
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
    }
}

@Composable
private fun Screen(
    store: NoteStore,
    hasPermission: Boolean,
    onAllow: () -> Unit,
    onRecord: () -> Unit,
    onStopRecording: () -> Unit,
) {
    val context = LocalContext.current
    val pending by store.pendingCount.collectAsStateWithLifecycle()
    val state by Recording.state.collectAsStateWithLifecycle()
    val recording = state.recording
    var elapsed by remember { mutableLongStateOf(0L) }

    LaunchedEffect(recording) {
        while (recording) {
            elapsed = Recording.elapsedMs()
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
                onClick = onAllow,
                label = { Text(stringResource(R.string.grant_permission)) },
                colors = ChipDefaults.primaryChipColors(),
            )
            return@Column
        }

        Text(
            text = when {
                recording -> stringResource(R.string.recording, formatElapsed(elapsed))
                state.failed -> stringResource(R.string.recording_failed)
                else -> stringResource(R.string.tap_to_record)
            },
            textAlign = TextAlign.Center,
        )
        // Same look as on the tile: a red disc inside a halo that gets stronger while recording.
        Box(
            modifier = Modifier
                .padding(vertical = 6.dp)
                .size(84.dp)
                .background(Color(if (recording) 0x80E53935 else 0x33E53935), CircleShape),
            contentAlignment = Alignment.Center,
        ) {
            Button(
                onClick = if (recording) onStopRecording else onRecord,
                modifier = Modifier.size(66.dp),
                colors = ButtonDefaults.buttonColors(backgroundColor = Color(0xFFE53935)),
            ) {
                Icon(
                    painter = painterResource(if (recording) R.drawable.ic_stop else R.drawable.ic_mic),
                    contentDescription = stringResource(if (recording) R.string.stop else R.string.record),
                    modifier = Modifier.size(34.dp),
                    tint = Color.White,
                )
            }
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
