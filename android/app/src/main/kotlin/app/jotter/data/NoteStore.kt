package app.jotter.data

import android.content.Context
import android.net.Uri
import androidx.documentfile.provider.DocumentFile
import app.jotter.core.BackupPrune
import app.jotter.core.NoteNaming
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

/** One recording in the audio folder with its optional transcript file. */
data class Note(
    val baseName: String,
    val extension: String,
    val audio: DocumentFile,
    val transcript: DocumentFile?,
    val modifiedAt: Long,
) {
    val fileName get() = "$baseName.$extension"
    val named get() = NoteNaming.isAlreadyNamed(baseName)
    val key get() = baseName
}

/** Reads and writes the audio folder through the Storage Access Framework. All calls block: use a background dispatcher. */
class NoteStore(private val context: Context, treeUri: String) {
    private val resolver = context.contentResolver
    private val root: DocumentFile? = DocumentFile.fromTreeUri(context, Uri.parse(treeUri))

    val available get() = root != null && root.canRead() && root.canWrite()

    fun list(): List<Note> {
        // Every DocumentFile property is a separate query to the storage provider: read each name once and ask "is it a file"
        // only for recordings and transcripts, not for every entry (large folders listed several times per refresh).
        val entries = names()
        val transcripts = entries.filter { (f, name) -> name.endsWith(".txt", true) && f.isFile }
            .associate { (f, name) -> name.dropLast(4).lowercase() to f }
        return entries.mapNotNull { (f, name) ->
            val ext = name.substringAfterLast('.', "").lowercase()
            if (ext !in AUDIO_EXTENSIONS || !f.isFile) return@mapNotNull null
            val base = name.dropLast(ext.length + 1)
            Note(base, ext, f, transcripts[base.lowercase()], f.lastModified())
        }.sortedByDescending { it.modifiedAt }
    }

    /** The folder's entries with their names (one provider query per name). */
    private fun names(): List<Pair<DocumentFile, String>> =
        root?.listFiles().orEmpty().mapNotNull { f -> f.name?.let { f to it } }

    fun readTranscript(note: Note): String =
        note.transcript?.let { f -> resolver.openInputStream(f.uri)?.use { String(it.readBytes(), Charsets.UTF_8) } }.orEmpty()

    /** Creates or overwrites "<baseName>.txt" next to the recording. */
    fun writeTranscript(baseName: String, existing: DocumentFile?, text: String): DocumentFile {
        val dir = root ?: error("No audio folder")
        val file = existing ?: dir.createFile("text/plain", "$baseName.txt") ?: error("Cannot create transcript file")
        resolver.openOutputStream(file.uri, "wt")?.use { it.write(text.toByteArray(Charsets.UTF_8)) } ?: error("Cannot write transcript")
        return file
    }

    fun readAudio(note: Note): ByteArray =
        resolver.openInputStream(note.audio.uri)?.use { it.readBytes() } ?: error("Cannot read ${note.fileName}")

    fun sizeOf(note: Note): Long = note.audio.length()

    fun mimeOf(note: Note): String = when (note.extension) {
        "m4a", "mp4", "aac" -> "audio/mp4"
        "mp3" -> "audio/mpeg"
        "wav" -> "audio/wav"
        "ogg", "opus" -> "audio/ogg"
        "flac" -> "audio/flac"
        "3gp", "amr" -> "audio/3gpp"
        else -> "application/octet-stream"
    }

    /** Renames the recording and its transcript to [newBase]. Returns false if the provider refused. */
    fun rename(note: Note, newBase: String): Boolean {
        if (!note.audio.renameTo("$newBase.${note.extension}")) return false
        note.transcript?.renameTo("$newBase.txt")
        return true
    }

    fun delete(note: Note) {
        note.audio.delete()
        note.transcript?.delete()
    }

    /** Copies the recording unchanged into the "Backup" subfolder. Throws if the copy fails, so the caller keeps the original. */
    fun backup(note: Note) {
        val dir = root ?: error("No audio folder")
        val backupDir = dir.findFile(BACKUP_FOLDER)?.takeIf { it.isDirectory } ?: dir.createDirectory(BACKUP_FOLDER) ?: error("Cannot create backup folder")
        var name = note.fileName
        var i = 2
        while (backupDir.findFile(name) != null) name = "${note.baseName} ($i).${note.extension}".also { i++ }
        val target = backupDir.createFile(mimeOf(note), name) ?: error("Cannot create backup file")
        resolver.openInputStream(note.audio.uri)?.use { input ->
            resolver.openOutputStream(target.uri)?.use { out -> input.copyTo(out) } ?: error("Cannot write backup")
        } ?: error("Cannot read ${note.fileName}")
    }

    /** Deletes audio files directly inside the "Backup" folder whose copy is older than the period (file modified time = when the copy was made). Returns how many were removed. */
    fun pruneBackups(value: Int, unit: String, nowMillis: Long = System.currentTimeMillis()): Int {
        val backupDir = root?.findFile(BACKUP_FOLDER)?.takeIf { it.isDirectory } ?: return 0
        var removed = 0
        for (f in backupDir.listFiles()) {
            try {
                val ext = f.name?.substringAfterLast('.', "")?.lowercase() ?: continue
                if (!f.isFile || ext !in AUDIO_EXTENSIONS) continue
                if (BackupPrune.isOld(f.lastModified(), value, unit, nowMillis) && f.delete()) removed++
            } catch (_: Exception) { }
        }
        return removed
    }

    /** Writes a new recording "<baseName>.<ext>" into the audio folder from [input]. */
    fun createAudio(baseName: String, ext: String, input: java.io.InputStream) {
        val dir = root ?: error("No audio folder")
        val mime = when (ext) { "m4a", "mp4", "aac" -> "audio/mp4"; "mp3" -> "audio/mpeg"; "wav" -> "audio/wav"; else -> "application/octet-stream" }
        val file = dir.createFile(mime, "$baseName.$ext") ?: error("Cannot create $baseName.$ext")
        try {
            resolver.openOutputStream(file.uri)?.use { input.copyTo(it) } ?: error("Cannot write $baseName.$ext")
        } catch (e: Exception) {
            file.delete()
            throw e
        }
    }

    /** All base names in the folder, for the counter rule. */
    fun existingBaseNames(): List<String> = names().mapNotNull { (_, name) ->
        val ext = name.substringAfterLast('.', "").lowercase()
        if (ext in AUDIO_EXTENSIONS) name.dropLast(ext.length + 1) else null
    }   // names only: no file type or time queries

    fun fallbackTime(note: Note): LocalDateTime =
        LocalDateTime.ofInstant(Instant.ofEpochMilli(if (note.modifiedAt > 0) note.modifiedAt else System.currentTimeMillis()), ZoneId.systemDefault())

    companion object {
        const val BACKUP_FOLDER = "Backup"
        val AUDIO_EXTENSIONS = setOf("m4a", "mp3", "wav", "ogg", "opus", "aac", "flac", "amr", "3gp", "mp4")
    }
}
