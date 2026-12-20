package app.jotter.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.runtime.mutableStateOf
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
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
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
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.audio.AudioPlayer

/** The player under a note: position, seek bar, 5 second skips, speed. */
@Composable
fun PlayerBar(player: AudioPlayer) {
    val state by player.state.collectAsState()
    val loaded = state.key != null
    val speedLabel = stringResource(R.string.speed)
    val positionLabel = stringResource(R.string.position)
    var speedOpen by remember { mutableStateOf(false) }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    Surface(color = MaterialTheme.colorScheme.surfaceContainer) {
        Column(Modifier.fillMaxWidth().navigationBarsPadding().padding(horizontal = 16.dp).padding(top = 6.dp, bottom = 10.dp)) {
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                Text(formatDuration(state.positionMs.toLong()), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.primary)
                Slider(
                    value = state.positionMs.toFloat(),
                    onValueChange = { player.seekTo(it.toInt()) },
                    modifier = Modifier.weight(1f).padding(horizontal = 12.dp).semantics { contentDescription = positionLabel },
                    valueRange = 0f..state.durationMs.coerceAtLeast(1).toFloat(),
                    enabled = loaded,
                    colors = SliderDefaults.colors(inactiveTrackColor = Wave),
                )
                Text(formatDuration(state.durationMs.toLong()), style = MaterialTheme.typography.bodySmall, color = muted)
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.width(64.dp)) {
                    TextButton(onClick = { speedOpen = true }, enabled = loaded, modifier = Modifier.semantics { contentDescription = speedLabel }) {
                        Text(speedText(state.speed))
                    }
                    DropdownMenu(expanded = speedOpen, onDismissRequest = { speedOpen = false }) {
                        AudioPlayer.SPEEDS.forEach { speed ->
                            DropdownMenuItem(
                                text = { Text(speedText(speed)) },
                                trailingIcon = { if (speed == state.speed) Icon(Icons.Filled.Check, null) },
                                onClick = { speedOpen = false; player.setSpeed(speed) },
                            )
                        }
                    }
                }
                IconButton(onClick = { player.skip(-5000) }, enabled = loaded) { Icon(Icons.Filled.Replay5, stringResource(R.string.back_5)) }
                FilledIconButton(onClick = { player.toggle() }, modifier = Modifier.size(64.dp), enabled = loaded) {
                    Icon(
                        if (state.playing) Icons.Filled.Pause else Icons.Filled.PlayArrow,
                        stringResource(if (state.playing) R.string.pause else R.string.play),
                        Modifier.size(32.dp),
                    )
                }
                IconButton(onClick = { player.skip(5000) }, enabled = loaded) { Icon(Icons.Filled.Forward5, stringResource(R.string.forward_5)) }
                Spacer(Modifier.width(64.dp))
            }
        }
    }
}

private fun speedText(speed: Float) = speed.toString().removeSuffix(".0") + "x"
