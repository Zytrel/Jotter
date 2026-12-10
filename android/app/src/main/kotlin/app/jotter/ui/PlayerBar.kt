package app.jotter.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Description
import androidx.compose.material.icons.filled.Forward5
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Replay5
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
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
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.audio.AudioPlayer

/** Controls for the loaded recording. [onTranscript] is null where the transcript is already shown. */
@Composable
fun PlayerBar(player: AudioPlayer, onTranscript: ((String) -> Unit)?) {
    val state by player.state.collectAsState()
    val loaded = state.key != null
    val speedLabel = stringResource(R.string.speed)
    Surface(color = MaterialTheme.colorScheme.surfaceContainer) {
        Column(Modifier.fillMaxWidth().navigationBarsPadding().padding(horizontal = 16.dp, vertical = 8.dp)) {
            if (loaded) Text(state.title, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.labelLarge)
            Slider(
                value = state.positionMs.toFloat(),
                onValueChange = { player.seekTo(it.toInt()) },
                valueRange = 0f..state.durationMs.coerceAtLeast(1).toFloat(),
                enabled = loaded,
            )
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(formatDuration(state.positionMs.toLong()), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.primary)
                Text(formatDuration(state.durationMs.toLong()), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.primary)
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                IconButton(onClick = { state.key?.let { onTranscript?.invoke(it) } }, enabled = loaded && onTranscript != null) {
                    if (onTranscript != null) Icon(Icons.Filled.Description, stringResource(R.string.open_transcript))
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
                TextButton(onClick = { player.cycleSpeed() }, modifier = Modifier.semantics { contentDescription = speedLabel }) {
                    Text(state.speed.toString().removeSuffix(".0") + "x")
                }
            }
        }
    }
}
