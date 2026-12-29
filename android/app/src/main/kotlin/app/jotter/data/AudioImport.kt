package app.jotter.data

import android.content.ContentResolver
import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import android.provider.OpenableColumns
import android.webkit.MimeTypeMap
import app.jotter.R
import app.jotter.core.NoteNaming
import java.io.File
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

/**
 * Copies an audio file from elsewhere (the file picker, "Share" in another app) into the audio folder. It keeps its name as
 * the title, so it counts as named: it is transcribed, but never renamed, edited or deleted by the processing.
 */
object AudioImport {
    /** The base name of the note; the one that already holds exactly this audio when there is one. Blocks. */
    fun add(context: Context, store: NoteStore, uri: Uri): String {
        // Only what another app hands over: a file path or our own providers could name the app's private files.
        require(uri.scheme == ContentResolver.SCHEME_CONTENT && uri.authority?.startsWith(context.packageName) != true) { "Unsupported source" }
        val resolver = context.contentResolver
        var name = ""
        var modified = 0L
        resolver.query(uri, null, null, null, null)?.use { c ->
            if (c.moveToFirst()) {
                c.getColumnIndex(OpenableColumns.DISPLAY_NAME).takeIf { it >= 0 }?.let { name = c.getString(it).orEmpty() }
                c.getColumnIndex(DocumentsContract.Document.COLUMN_LAST_MODIFIED).takeIf { it >= 0 }?.let { modified = c.getLong(it) }
            }
        }
        val ext = extension(name, resolver.getType(uri)) ?: error(context.getString(R.string.import_unsupported, name.ifEmpty { uri.lastPathSegment.orEmpty() }))
        val stem = if (name.contains('.')) name.substringBeforeLast('.') else name

        val copy = File.createTempFile("import", ".$ext", context.cacheDir)
        try {
            (resolver.openInputStream(uri) ?: error(name)).use { from -> copy.outputStream().use { from.copyTo(it) } }
            require(copy.length() > 0) { name }
            store.holding(copy, ext, "")?.let { return it }
            // A file that once came from Jotter keeps its time and title.
            val own = NoteNaming.isAlreadyNamed(stem)
            val time = (if (own) NoteNaming.recordedAt(stem) else null)
                ?: LocalDateTime.ofInstant(Instant.ofEpochMilli(if (modified > 0) modified else System.currentTimeMillis()), ZoneId.systemDefault())
            val title = if (own) NoteNaming.titleOf(stem) else stem.ifBlank { "Audio" }
            val base = NoteNaming.build(time, NoteNaming.nextCounter(time, store.existingBaseNames()), title)
            store.createAudio(base, ext, copy)
            return base
        } finally {
            copy.delete()
        }
    }

    private fun extension(name: String, mime: String?): String? {
        name.substringAfterLast('.', "").lowercase().let { if (it in NoteStore.AUDIO_EXTENSIONS) return it }
        val byType = when (mime) {
            "audio/mpeg" -> "mp3"
            "audio/mp4", "audio/x-m4a" -> "m4a"
            "audio/ogg", "application/ogg" -> "ogg"
            "audio/x-wav", "audio/wav" -> "wav"
            else -> mime?.let { MimeTypeMap.getSingleton().getExtensionFromMimeType(it) }
        }
        return byType?.takeIf { it in NoteStore.AUDIO_EXTENSIONS }
    }
}
