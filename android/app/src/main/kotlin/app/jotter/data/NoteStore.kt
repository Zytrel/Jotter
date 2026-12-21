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

/** A recording in the "Recently deleted" folder; [deletedAt] is when the copy was made (epoch millis). */
data class TrashItem(
    val baseName: String,
    val extension: String,
    val audio: DocumentFile,
    val transcript: DocumentFile?,
    val deletedAt: Long,
) {
    val title get() = if (NoteNaming.isAlreadyNamed(baseName)) NoteNaming.titleOf(baseName) else baseName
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

    fun mimeOf(note: Note): String = mimeOfExtension(note.extension)

    private fun mimeOfExtension(extension: String): String = when (extension) {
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

    // --- Recently deleted ---

    private fun trashDir(create: Boolean): DocumentFile? {
        val dir = root ?: return null
        val existing = dir.findFile(TRASH_FOLDER)?.takeIf { it.isDirectory }
        return existing ?: if (create) dir.createDirectory(TRASH_FOLDER) ?: error("Cannot create the Recently deleted folder") else null
    }

    /** Copies [file] into [target] under a free name. Throws (leaving nothing behind) if the copy fails. */
    private fun copyInto(file: DocumentFile, target: DocumentFile, mime: String) {
        val fileName = file.name ?: error("Unnamed file")
        val ext = fileName.substringAfterLast('.', "")
        val base = if (ext.isEmpty()) fileName else fileName.dropLast(ext.length + 1)
        var name = fileName
        var i = 2
        while (target.findFile(name) != null) name = (if (ext.isEmpty()) "$base ($i)" else "$base ($i).$ext").also { i++ }
        val copy = target.createFile(mime, name) ?: error("Cannot create $name")
        try {
            resolver.openInputStream(file.uri)?.use { input ->
                resolver.openOutputStream(copy.uri)?.use { out -> input.copyTo(out) } ?: error("Cannot write $name")
            } ?: error("Cannot read $fileName")
        } catch (e: Exception) {
            copy.delete()
            throw e
        }
    }

    /** Copies [file] into [target] under a free name, then removes the original. Throws before the original is touched if the copy fails. */
    private fun moveInto(file: DocumentFile, target: DocumentFile, mime: String) {
        copyInto(file, target, mime)
        file.delete()
    }

    // --- Google Drive sync (see cloud/SafLocalFolder) ---

    /** The files directly inside the audio folder, with their names. */
    fun files(): List<Pair<DocumentFile, String>> = names().filter { (f, _) -> f.isFile }

    fun find(name: String): DocumentFile? = root?.findFile(name)?.takeIf { it.isFile }

    fun createFile(mime: String, name: String): DocumentFile? = root?.createFile(mime, name)

    /** Takes one file away: into "Recently deleted" when [toTrash], otherwise for good. */
    fun removeFile(file: DocumentFile, toTrash: Boolean) {
        if (!toTrash) { file.delete(); return }
        val trash = trashDir(create = true) ?: error("No audio folder")
        moveInto(file, trash, mimeOfName(file.name.orEmpty()))
    }

    /** Keeps a copy of a file in the "Replaced" folder (a version that lost against a newer one from Drive). */
    fun keepReplaced(file: DocumentFile) {
        val dir = root ?: error("No audio folder")
        val target = dir.findFile(REPLACED_FOLDER)?.takeIf { it.isDirectory } ?: dir.createDirectory(REPLACED_FOLDER) ?: error("Cannot create the Replaced folder")
        copyInto(file, target, mimeOfName(file.name.orEmpty()))
    }

    private fun mimeOfName(name: String) = if (name.endsWith(".txt", true)) "text/plain" else mimeOfExtension(name.substringAfterLast('.', "").lowercase())

    /** Moves the recording and its transcript into the "Recently deleted" folder. */
    fun moveToTrash(note: Note) {
        val trash = trashDir(create = true) ?: error("No audio folder")
        moveInto(note.audio, trash, mimeOf(note))
        note.transcript?.let { moveInto(it, trash, "text/plain") }
    }

    fun listTrash(): List<TrashItem> {
        val trash = trashDir(create = false) ?: return emptyList()
        val entries = trash.listFiles().mapNotNull { f -> f.name?.let { f to it } }
        val transcripts = entries.filter { (f, name) -> name.endsWith(".txt", true) && f.isFile }.associate { (f, name) -> name.dropLast(4).lowercase() to f }
        return entries.mapNotNull { (f, name) ->
            val ext = name.substringAfterLast('.', "").lowercase()
            if (ext !in AUDIO_EXTENSIONS || !f.isFile) return@mapNotNull null
            val base = name.dropLast(ext.length + 1)
            TrashItem(base, ext, f, transcripts[base.lowercase()], f.lastModified())
        }.sortedByDescending { it.deletedAt }
    }

    /** Moves a recording back into the audio folder. Returns false when the folder is not usable. */
    fun restore(item: TrashItem): Boolean {
        val dir = root ?: return false
        moveInto(item.audio, dir, mimeOfExtension(item.extension))
        item.transcript?.let { moveInto(it, dir, "text/plain") }
        return true
    }

    fun deleteForever(item: TrashItem) {
        item.audio.delete()
        item.transcript?.delete()
    }

    /** Removes items older than [days]; returns how many. */
    fun purgeTrash(days: Int, nowMillis: Long = System.currentTimeMillis()): Int {
        val cutoff = nowMillis - days * 24L * 60 * 60 * 1000
        var removed = 0
        for (item in listTrash()) {
            if (item.deletedAt in 1 until cutoff) { deleteForever(item); removed++ }
        }
        return removed
    }

    /** Creates or removes ".nomedia", which makes gallery and music apps skip the folder. */
    fun setHiddenFromMedia(hidden: Boolean) {
        val dir = root ?: return
        val marker = dir.findFile(NOMEDIA)
        if (hidden && marker == null) dir.createFile("application/octet-stream", NOMEDIA)
        else if (!hidden && marker != null) marker.delete()
    }

    fun isHiddenFromMedia(): Boolean = root?.findFile(NOMEDIA) != null

    /** Copies the recording unchanged into the "Backup" subfolder and returns the copy's name. Throws if the copy fails, so the caller keeps the original. */
    fun backup(note: Note): String {
        val dir = root ?: error("No audio folder")
        val backupDir = dir.findFile(BACKUP_FOLDER)?.takeIf { it.isDirectory } ?: dir.createDirectory(BACKUP_FOLDER) ?: error("Cannot create backup folder")
        var name = note.fileName
        var i = 2
        while (backupDir.findFile(name) != null) name = "${note.baseName} ($i).${note.extension}".also { i++ }
        val target = backupDir.createFile(mimeOf(note), name) ?: error("Cannot create backup file")
        try {
            resolver.openInputStream(note.audio.uri)?.use { input ->
                resolver.openOutputStream(target.uri)?.use { out -> input.copyTo(out) } ?: error("Cannot write backup")
            } ?: error("Cannot read ${note.fileName}")
        } catch (e: Exception) {
            target.delete()
            throw e
        }
        return name
    }

    /** A copy in the "Backup" subfolder by its name; null when it is gone. */
    fun findBackup(name: String): DocumentFile? =
        root?.findFile(BACKUP_FOLDER)?.takeIf { it.isDirectory }?.findFile(name)?.takeIf { it.isFile }

    /** Copies [file] (a recording or a backup) into the private [target] file. */
    fun copyOut(file: DocumentFile, target: java.io.File) {
        resolver.openInputStream(file.uri)?.use { input -> target.outputStream().use { input.copyTo(it) } } ?: error("Cannot read ${file.name}")
    }

    /** Replaces the content of the recording with [source]. Throws when the provider refuses. */
    fun replaceAudio(note: Note, source: java.io.File) {
        resolver.openOutputStream(note.audio.uri, "wt")?.use { out -> source.inputStream().use { it.copyTo(out) } } ?: error("Cannot write ${note.fileName}")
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
        val file = dir.createFile(mimeOfExtension(ext), "$baseName.$ext") ?: error("Cannot create $baseName.$ext")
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
        const val REPLACED_FOLDER = "Replaced"
        const val TRASH_FOLDER = "Recently deleted"
        const val NOMEDIA = ".nomedia"
        val AUDIO_EXTENSIONS = setOf("m4a", "mp3", "wav", "ogg", "opus", "aac", "flac", "amr", "3gp", "mp4")
    }
}
