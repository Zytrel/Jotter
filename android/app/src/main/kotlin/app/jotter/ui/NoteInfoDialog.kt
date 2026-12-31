package app.jotter.ui

import android.app.Application
import android.content.Context
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.cloud.DriveManager
import app.jotter.core.DriveSync
import app.jotter.core.LocalFile
import app.jotter.core.NoteInfo
import app.jotter.core.TranscriptSource
import app.jotter.data.AudioProperties
import app.jotter.data.Note
import app.jotter.data.NoteStore
import app.jotter.data.TranscriptSources
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

/**
 * The properties of the open note, the same rows in the same order as the Windows app's info window. What the recording does
 * not tell is left out. The dialog appears once the file is read; the values can be selected and copied.
 */
@Composable
fun NoteInfoDialog(note: Note, recordedAt: Long, folderUri: String, processing: List<Int>, onDismiss: () -> Unit) {
    val context = LocalContext.current.applicationContext
    val locale = LocalConfiguration.current.locales[0]
    val loaded by produceState<Details?>(null, note) {
        value = withContext(Dispatchers.IO) { Details.read(context, note, folderUri) }
    }
    val details = loaded ?: return
    val audio = details.audio
    val transcription = details.source?.let { madeBy(it) }
    val title = details.titled?.let { madeBy(it) }
    val done = processing.map { stringResource(it) }.joinToString("  ·  ")
    val synced = when (details.problem) {
        null -> details.synced?.let { stringResource(if (it) R.string.info_synced else R.string.info_not_synced) }
        else -> stringResource(R.string.info_sync_failed) + " · " +
            stringResource(if (details.problem == DriveSync.NAME_PROBLEM) R.string.info_sync_name else R.string.info_sync_file)
    }
    val bitrate = audio.bitsPerSecond ?: NoteInfo.averageBitrate(audio.size, audio.durationMs ?: 0)
    // The date fixed on Drive with the first upload, else the one of the note (its name, else its file).
    val recorded = DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
        .format(details.recorded ?: Instant.ofEpochMilli(recordedAt).atZone(ZoneId.systemDefault()).toLocalDateTime())
    val rows = listOf(
        R.string.info_file_name to note.fileName,
        R.string.info_format to NoteInfo.formatName(note.extension, audio.codec),
        R.string.info_bitrate to bitrate?.let { NoteInfo.bitrate(it) },
        R.string.info_sample_rate to audio.sampleRate?.let { NoteInfo.sampleRate(it, locale) },
        R.string.info_channels to audio.channels?.let { NoteInfo.channels(it) },
        R.string.info_duration to audio.durationMs?.let { formatDuration(it) },
        R.string.info_size to NoteInfo.size(audio.size, locale),
        R.string.info_recorded to recorded,
        R.string.info_transcription to transcription,
        R.string.info_title to title,
        R.string.info_processing to done,
        R.string.info_sync to synced,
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

@Composable
private fun madeBy(by: TranscriptSource) =
    "${stringResource(if (by.cloud) R.string.info_cloud else if (by.fallback) R.string.info_fallback else R.string.info_local)} · ${by.details}"

/** What is read from the files before the dialog shows. */
private data class Details(val audio: AudioProperties, val source: TranscriptSource?, val titled: TranscriptSource?, val synced: Boolean?, val problem: String?, val recorded: LocalDateTime?) {
    companion object {
        fun read(context: Context, note: Note, folderUri: String): Details {
            val store = NoteStore(context, folderUri)
            val source = note.transcript?.let { file ->
                runCatching { store.transcriptBytes(file) }.getOrNull()?.let { TranscriptSources(context).get(TranscriptSources.key(note.baseName, it)).first }
            }
            val files = listOfNotNull(note.audio, note.transcript).map { LocalFile(it.name.orEmpty(), it.length(), it.lastModified()) }
            val drive = DriveManager.get(context as Application)
            val titled = TranscriptSources(context, titles = true).get(TranscriptSource.titleKey(note.baseName)).first
            return Details(AudioProperties.read(context, note), source, titled, drive.isSynced(files), files.firstNotNullOfOrNull { drive.problemOf(it.name) },
                drive.recordedDates()[note.baseName.lowercase()])
        }
    }
}
