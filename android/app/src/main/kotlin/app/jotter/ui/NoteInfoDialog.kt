package app.jotter.ui

import android.net.Uri
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.core.NoteInfo
import app.jotter.data.AudioProperties
import app.jotter.data.Note
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

/**
 * The properties of the open note, the same rows in the same order as the Windows app's info window. What the recording does
 * not tell is left out. The dialog appears once the file is read; the values can be selected and copied.
 */
@Composable
fun NoteInfoDialog(note: Note, recordedAt: Long, folderUri: String, onDismiss: () -> Unit) {
    val context = LocalContext.current.applicationContext
    val locale = LocalConfiguration.current.locales[0]
    val properties by produceState<AudioProperties?>(null, note) {
        value = withContext(Dispatchers.IO) { AudioProperties.read(context, note) }
    }
    val audio = properties ?: return
    val bitrate = audio.bitsPerSecond ?: NoteInfo.averageBitrate(audio.size, audio.durationMs ?: 0)
    val recorded = DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
        .format(Instant.ofEpochMilli(recordedAt).atZone(ZoneId.systemDefault()))
    val rows = listOf(
        R.string.info_file_name to note.fileName,
        R.string.info_format to NoteInfo.formatName(note.extension, audio.codec),
        R.string.info_bitrate to bitrate?.let { NoteInfo.bitrate(it) },
        R.string.info_sample_rate to audio.sampleRate?.let { NoteInfo.sampleRate(it, locale) },
        R.string.info_channels to audio.channels?.let { NoteInfo.channels(it) },
        R.string.info_duration to audio.durationMs?.let { formatDuration(it) },
        R.string.info_size to NoteInfo.size(audio.size, locale),
        R.string.info_recorded to recorded,
        R.string.info_folder to Uri.decode(folderUri).substringAfterLast(':'),
    )
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.info)) },
        text = {
            SelectionContainer {
                Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    rows.forEach { (label, value) ->
                        if (!value.isNullOrEmpty()) {
                            Column {
                                Text(stringResource(label), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                Text(value, style = MaterialTheme.typography.bodyMedium)
                            }
                        }
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.close)) } },
    )
}
