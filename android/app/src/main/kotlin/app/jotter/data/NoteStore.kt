package app.jotter.data

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import androidx.documentfile.provider.DocumentFile
import app.jotter.core.AudioWork
import app.jotter.core.BackupPrune
import app.jotter.core.LocalFile
import app.jotter.core.NoteNaming
import app.jotter.core.NoteTrail
import app.jotter.core.NoteTransfer
import app.jotter.core.RunNote
import app.jotter.core.TranscriptPreview
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

/** One recording in the audio folder with its optional transcript file. */
data class Note(
    override val baseName: String,
    val extension: String,
    val audio: DocumentFile,
    val transcript: DocumentFile?,
    val modifiedAt: Long,
    /** Size of the recording in bytes as the folder listing gave it; 0 when it did not say. */
    val size: Long = 0,
    /** Changes when the transcript file does (its time and size from the folder listing); empty without a transcript. */
    val transcriptStamp: String = "",
) : RunNote {
    override val fileName get() = "$baseName.$extension"
    override val named get() = NoteNaming.isAlreadyNamed(baseName)
    override val hasTranscript get() = transcript != null
    val key get() = baseName
    val version get() = NoteTrail.Version(baseName, size, modifiedAt, transcriptStamp)
    val audioRevision get() = AudioWork.Revision(extension, size, modifiedAt)
    /** Changes when the audio does, not with the name; another recording can have the same. Null when the folder does not say enough. See [AudioWork.version]. */
    val audioVersion get() = AudioWork.version(extension, size, modifiedAt)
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
class NoteStore(private val context: Context, val treeUri: String) {
    val owed by lazy { OwedEdits(context, treeUri) }
    val owedTitles by lazy { OwedTitles(context, treeUri) }
    val silent by lazy { SilentNotes(context, treeUri) }
    private val resolver = context.contentResolver
    private val root: DocumentFile? = DocumentFile.fromTreeUri(context, Uri.parse(treeUri))

    // The app's own storage needs no grant, and Android reports none for it: canRead would say no.
    val available get() = root != null && (AppStorage.isAppStorage(context, treeUri) || root.canRead() && root.canWrite())

    /** What [entries] does with a folder that cannot be read, or not all of it. */
    private enum class Listing {
        /** Gives what there is, maybe nothing. */
        Any,
        /** Throws instead of giving nothing: for the list of recordings, where nothing means that there are none. */
        NotFalselyEmpty,
        /** Throws unless it is all there: for the Drive sync, where a missing file means a deleted one. */
        Complete,
    }

    /** Metadata scans need no document handles. A lookup by name only needs the matching handle. */
    internal class Entry(val name: String, val isFile: Boolean, val size: Long, val modified: Long, resolve: () -> DocumentFile) {
        val file by lazy(LazyThreadSafetyMode.NONE, resolve)
    }

    /**
     * The children of [dir] with name, kind, size and time from a single query. (Through DocumentFile every property of every
     * file is a query of its own, and finding one file by name asks for the name of each: a few hundred recordings then cost
     * thousands of calls per refresh and far more per Drive sync.) Falls back to DocumentFile when the provider refuses.
     * That fallback turns a failed query into an empty list; [listing] says when that has to throw instead.
     */
    private fun entries(listing: Listing): List<Entry> = entries(root, listing)

    private fun entries(dir: DocumentFile? = root, listing: Listing = Listing.Any): List<Entry> {
        if (dir == null) {
            if (listing != Listing.Any) error("No audio folder")
            return emptyList()
        }
        try {
            val children = DocumentsContract.buildChildDocumentsUriUsingTree(dir.uri, DocumentsContract.getDocumentId(dir.uri))
            val columns = arrayOf(
                DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                DocumentsContract.Document.COLUMN_MIME_TYPE, DocumentsContract.Document.COLUMN_SIZE, DocumentsContract.Document.COLUMN_LAST_MODIFIED,
            )
            resolver.query(children, columns, null, null, null)?.use { c ->
                if ((listing == Listing.Complete || listing == Listing.NotFalselyEmpty && c.count == 0) && incomplete(c))
                    error("The listing is incomplete")
                val out = ArrayList<Entry>(c.count)
                while (c.moveToNext()) {
                    val id = c.getString(0) ?: continue
                    val name = c.getString(1) ?: continue
                    val mime = c.getString(2)
                    out += Entry(
                        name, !mime.isNullOrEmpty() && mime != DocumentsContract.Document.MIME_TYPE_DIR,
                        if (c.isNull(3)) 0L else c.getLong(3), if (c.isNull(4)) 0L else c.getLong(4),
                    ) {
                        DocumentFile.fromTreeUri(context, DocumentsContract.buildDocumentUriUsingTree(dir.uri, id))
                            ?: error("Cannot access $name")
                    }
                }
                return out
            }
            if (listing != Listing.Any) error("No answer from the storage provider")
        } catch (e: Exception) {
            val failure = IllegalStateException("Cannot list the audio folder: ${e.message}", e)
            if (listing == Listing.Complete) throw failure
            android.util.Log.w("Jotter", "Listing the folder in one query failed: ${e.message}")
            return oneByOne(dir).ifEmpty { if (listing == Listing.Any) emptyList() else throw failure }
        }
        return oneByOne(dir)
    }

    private fun oneByOne(dir: DocumentFile): List<Entry> =
        dir.listFiles().mapNotNull { f -> f.name?.let { Entry(it, f.isFile, f.length(), f.lastModified()) { f } } }

    /**
     * The child of [dir] with exactly this name, from one query. (DocumentFile.findFile asks the provider for the name of every
     * child, one call each: with a few hundred recordings every delete, backup and replaced copy took seconds.)
     */
    private fun child(dir: DocumentFile, name: String, folder: Boolean = false): DocumentFile? =
        entries(dir).firstOrNull { it.name == name && it.isFile != folder }?.file

    /** The subfolder [name] of [dir]; created when [create] and missing (null when it cannot be created). */
    private fun subfolder(dir: DocumentFile, name: String, create: Boolean): DocumentFile? =
        child(dir, name, folder = true) ?: if (create) dir.createDirectory(name) else null

    /** The names in [dir] (files and folders), in one query: for picking a free name. */
    private fun namesIn(dir: DocumentFile): Set<String> = entries(dir).mapTo(HashSet()) { it.name }

    /** [reserved] also includes transcript-only names, which must not be taken by a rename. One listing for both. */
    fun list(reserved: MutableSet<String>? = null): List<Note> {
        val entries = rootEntries(Listing.NotFalselyEmpty)
        val transcripts = entries.filter { it.isFile && it.name.endsWith(".txt", true) }
            .associateBy { it.name.dropLast(4).lowercase() }
        reserved?.addAll(transcripts.keys)
        return entries.mapNotNull { e ->
            val name = e.name
            val ext = name.substringAfterLast('.', "").lowercase()
            if (ext !in AUDIO_EXTENSIONS || !e.isFile) return@mapNotNull null
            val base = name.dropLast(ext.length + 1)
            reserved?.add(base.lowercase())
            val text = transcripts[base.lowercase()]
            Note(base, ext, e.file, text?.file, e.modified, e.size, text?.let { "${it.modified}-${it.size}" }.orEmpty())
        }.sortedByDescending { it.modifiedAt }
    }

    fun readTranscriptOrNull(note: Note): String? = transcriptBytes(note.transcript)?.toString(Charsets.UTF_8)

    fun preview(note: Note): String? =
        note.transcript?.let { resolver.openInputStream(it.uri)?.reader()?.use(TranscriptPreview::read) }

    /** The transcript file as it is stored; null when there is none. */
    fun transcriptBytes(file: DocumentFile?): ByteArray? =
        file?.let { f -> resolver.openInputStream(f.uri)?.use { it.readBytes() } }

    /** Use the same verified, recoverable write as a synced transcript. Never truncate the only copy first. */
    fun writeTranscript(baseName: String, existing: DocumentFile?, text: String): DocumentFile {
        val tmp = java.io.File.createTempFile("transcript-", ".txt", context.cacheDir)
        try {
            tmp.writeText(text)
            return put(existing?.name ?: "$baseName.txt", tmp, existing)
        } finally {
            tmp.delete()
        }
    }

    fun readAudio(note: Note): ByteArray =
        resolver.openInputStream(note.audio.uri)?.use { it.readBytes() } ?: error("Cannot read ${note.fileName}")

    /** The recording as a stream, for the caller to close; null when it cannot be opened. */
    fun openAudio(note: Note): java.io.InputStream? = runCatching { resolver.openInputStream(note.audio.uri) }.getOrNull()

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

    /**
     * [note] as it is in the folder now, also under a name it got since it was listed (see [trail]); null when it is gone.
     * [before]: the names in the folder at an earlier time, for a rename nobody told about.
     */
    fun current(note: Note, before: Collection<String> = emptyList(), notes: List<Note> = list()): Note? {
        val sameType = notes.filter { it.extension == note.extension }
        val name = trail.find(note.baseName, before, sameType.map { it.baseName }, treeUri) ?: return null
        return sameType.first { it.baseName == name }
    }

    /**
     * Renames the recording and its transcript to [newBase]. Returns false if the provider refused; the recording then has its old
     * name. If it cannot get that back, it counts as renamed: its star and its copy on a watch must follow it.
     */
    fun rename(note: Note, newBase: String): Boolean {
        val moved = trail.rename(treeUri, note.baseName, newBase) {
            if (!note.audio.renameTo("$newBase.${note.extension}")) false
            else if (note.transcript?.renameTo("$newBase.txt") != false) true
            else !note.audio.renameTo(note.fileName)
        }
        if (!moved) return false
        owed.renamed(note.fileName, "$newBase.${note.extension}")
        WatchCopies(context).renamed(treeUri, note.fileName, "$newBase.${note.extension}")
        return true
    }

    /** Deletes the recording for good; the copy a watch kept goes too. */
    fun delete(note: Note) {
        // The watch copy goes with the recording, also when the transcript then refuses to.
        transfer.deletePair(note.baseName, note.audio, note.transcript, ::removed) { WatchCopies(context).deleted(treeUri, note.fileName) }
    }

    // --- Recently deleted ---

    /** The folder; created when it is missing. */
    private fun trashDir(): DocumentFile =
        subfolder(root ?: error("No audio folder"), TRASH_FOLDER, create = true) ?: error("Cannot create the Recently deleted folder")

    private val transfer = NoteTransfer(AUDIO_EXTENSIONS)
    /** The parts of a note that go to "Recently deleted" one after the other (see [removeFile]). */
    private val pairs = transfer.Pairs()

    /**
     * Copies [file] into [target] as [name]. Throws (leaving nothing behind) if the copy fails or cannot have that name. Without
     * a file type: Android adds an ending of its own where it takes the type and the ending for different ones ("x.aac.m4a").
     */
    private fun copyAs(file: DocumentFile, target: DocumentFile, name: String): DocumentFile {
        val copy = target.createFile("application/octet-stream", name) ?: error("Cannot create $name")
        try {
            check(copy.name == name) { "Name already taken: $name" }
            resolver.openInputStream(file.uri)?.use { input ->
                resolver.openOutputStream(copy.uri)?.use { out -> input.copyTo(out) } ?: error("Cannot write $name")
            } ?: error("Cannot read $name")
        } catch (e: Exception) {
            copy.delete()
            throw e
        }
        return copy
    }

    /** Copies [file] into [target] as [name], then removes the original. Throws before the original is touched if the copy fails. */
    private fun moveAs(file: DocumentFile, target: DocumentFile, name: String) {
        val copy = copyAs(file, target, name)
        if (!file.delete()) {
            // A retry should not leave another copy each time. Keep the copy if the source might already be gone.
            if (file.exists()) copy.delete()
            error("Cannot remove ${file.name}")
        }
    }

    // --- Google Drive sync (see cloud/SafLocalFolder) ---

    /** Name, size and time of every file directly inside the audio folder, in one query (after an interrupted write was finished). Throws when the listing fails. */
    fun fileStamps(): List<LocalFile> = rootEntries(Listing.Complete).filter { it.isFile }.map { LocalFile(it.name, it.size, it.modified) }

    /** One strict snapshot per watch pass. Resolve only the documents that actually need reading. */
    internal fun watchFiles() = rootEntries(Listing.Complete).filter { it.isFile }.associateBy { it.name }

    internal fun audioDigest(file: DocumentFile) =
        hex(sha256(resolver.openInputStream(file.uri) ?: error("Cannot read recording")))

    fun find(name: String): DocumentFile? = entries().firstOrNull { it.isFile && it.name == name }?.file

    /**
     * Takes one file away: into "Recently deleted" when [toTrash], otherwise for good. [deleted]: its recording was deleted (on
     * another device), so the copy a watch kept goes too; false for a file whose recording is still here under another name.
     */
    fun removeFile(file: DocumentFile, toTrash: Boolean, deleted: Boolean = true) {
        val name = file.name.orEmpty()
        check(name.isNotEmpty()) { "Unnamed file" }
        if (toTrash) {
            val trash = trashDir()
            moveAs(file, trash, pairs.nameFor(name, namesIn(root!!), namesIn(trash)))
        } else check(file.delete()) { "Cannot remove $name" }
        WatchCopies(context).run { if (deleted) deleted(treeUri, name) else removed(treeUri, name) }
    }

    /** Keeps a copy of a file in the "Replaced" folder (a version that lost against a newer one from Drive). */
    fun keepReplaced(file: DocumentFile) {
        val dir = root ?: error("No audio folder")
        val target = subfolder(dir, REPLACED_FOLDER, create = true) ?: error("Cannot create the Replaced folder")
        copyAs(file, target, transfer.free(file.name ?: error("Unnamed file"), namesIn(target)))
    }

    private fun mimeOfName(name: String) = if (name.endsWith(".txt", true)) "text/plain" else mimeOfExtension(name.substringAfterLast('.', "").lowercase())

    /** Choose the suffix once. Copy both files before removing either source. [moved] gets the new name once the recording is there. */
    private fun moveNote(audio: DocumentFile, text: DocumentFile?, target: DocumentFile, base: String, ext: String, moved: (String) -> Unit) {
        val free = transfer.freeBase(base, namesIn(target))
        val name = "$free.$ext"
        val recording = copyAs(audio, target, name)
        val transcript = try {
            text?.let { copyAs(it, target, "$free.txt") }
        } catch (e: Exception) {
            recording.delete()
            throw e
        }
        if (!audio.delete()) {
            if (audio.exists()) { recording.delete(); transcript?.delete() }
            error("Cannot remove $base.$ext")
        }
        moved(name)
        if (text != null && !text.delete() && text.exists()) error("Cannot remove $base.txt")
    }

    /** Moves the recording and its transcript into the "Recently deleted" folder. */
    fun moveToTrash(note: Note) {
        val trash = trashDir()
        moveNote(note.audio, note.transcript, trash, note.baseName, note.extension) { WatchCopies(context).deleted(treeUri, note.fileName) }
    }

    /** Throws when the folder cannot be read: that must not look as if nothing had been deleted. */
    fun listTrash(): List<TrashItem> {
        val trash = entries(Listing.Complete).firstOrNull { it.name == TRASH_FOLDER && !it.isFile }?.file ?: return emptyList()
        val entries = entries(trash, Listing.Complete)
        val transcripts = entries.filter { it.isFile && it.name.endsWith(".txt", true) }.associateBy { it.name.dropLast(4).lowercase() }
        return entries.mapNotNull { e ->
            val ext = e.name.substringAfterLast('.', "").lowercase()
            if (ext !in AUDIO_EXTENSIONS || !e.isFile) return@mapNotNull null
            val base = e.name.dropLast(ext.length + 1)
            TrashItem(base, ext, e.file, transcripts[base.lowercase()]?.file, e.modified)
        }.sortedByDescending { it.deletedAt }
    }

    /** Moves a recording back into the audio folder. Returns false when the folder is not usable. */
    fun restore(item: TrashItem): Boolean {
        val dir = root ?: return false
        moveNote(item.audio, item.transcript, dir, item.baseName, item.extension) { name ->
            WatchCopies(context).restored(treeUri, "${item.baseName}.${item.extension}", name)
        }
        return true
    }

    fun deleteForever(item: TrashItem) {
        transfer.deletePair(item.baseName, item.audio, item.transcript, ::removed)
    }

    /** A file that is gone already (removed by another app or a sync) counts: nothing is left to protect then. */
    private fun removed(file: DocumentFile) = file.delete() || !file.exists()

    /** Deletes every item for good. One that cannot be deleted does not keep the others; it is reported at the end. */
    fun emptyTrash() {
        listTrash().mapNotNull { runCatching { deleteForever(it) }.exceptionOrNull() }.firstOrNull()?.let { throw it }
    }

    /** Removes items older than [days] that are not starred ([keep] gets the name without extension); returns how many. */
    fun purgeTrash(days: Int, nowMillis: Long = System.currentTimeMillis(), keep: (String) -> Boolean = { false }): Int {
        val cutoff = nowMillis - days * 24L * 60 * 60 * 1000
        var removed = 0
        for (item in listTrash()) {
            if (item.deletedAt !in 1 until cutoff || keep(item.baseName)) continue
            runCatching { deleteForever(item) }.onSuccess { removed++ }
                .onFailure { android.util.Log.w("Jotter", "Recently deleted: ${it.message}") }   // the others still go
        }
        return removed
    }

    /** Creates or removes ".nomedia", which makes gallery and music apps skip the folder. */
    fun setHiddenFromMedia(hidden: Boolean) {
        val dir = root ?: return
        val marker = entries(dir).firstOrNull { it.name == NOMEDIA }?.file
        if (hidden && marker == null) dir.createFile("application/octet-stream", NOMEDIA)
        else if (!hidden && marker != null) marker.delete()
    }

    /** Copies the recording unchanged into the "Backup" subfolder and returns the copy's name. Throws if the copy fails, so the caller keeps the original. */
    fun backup(note: Note): String {
        val dir = root ?: error("No audio folder")
        val backupDir = subfolder(dir, BACKUP_FOLDER, create = true) ?: error("Cannot create backup folder")
        var name = note.fileName
        var i = 2
        val taken = namesIn(backupDir)
        while (name in taken) name = "${note.baseName} ($i).${note.extension}".also { i++ }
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

    /** Puts [source] into the "Backup" subfolder as [fileName] (or "name (2).ext" and so on when taken) and returns the copy's name. */
    fun backupFrom(source: java.io.File, fileName: String): String {
        val dir = root ?: error("No audio folder")
        val backupDir = subfolder(dir, BACKUP_FOLDER, create = true) ?: error("Cannot create backup folder")
        val base = fileName.substringBeforeLast('.')
        val extension = fileName.substringAfterLast('.', "")
        var name = fileName
        var i = 2
        val taken = namesIn(backupDir)
        while (name in taken) name = "$base ($i).$extension".also { i++ }
        val target = backupDir.createFile(mimeOfName(fileName), name) ?: error("Cannot create backup file")
        try {
            resolver.openOutputStream(target.uri)?.use { out -> source.inputStream().use { it.copyTo(out) } } ?: error("Cannot write backup")
        } catch (e: Exception) {
            target.delete()
            throw e
        }
        return target.name ?: name
    }

    /** A copy in the "Backup" subfolder by its name; null when it is gone. */
    fun findBackup(name: String): DocumentFile? = entries(backupDir()).firstOrNull { it.isFile && it.name == name }?.file

    private fun backupDir(): DocumentFile? = entries().firstOrNull { !it.isFile && it.name == BACKUP_FOLDER }?.file

    /** Copies [file] (a recording or a backup) into the private [target] file. */
    fun copyOut(file: DocumentFile, target: java.io.File) {
        resolver.openInputStream(file.uri)?.use { input -> target.outputStream().use { input.copyTo(it) } } ?: error("Cannot read ${file.name}")
    }

    /** Replaces the content of the recording with [source]; [previous] is what it holds now, if the caller has that. See [put]. */
    fun replaceAudio(note: Note, source: java.io.File, previous: java.io.File? = null) {
        val now = current(note)?.takeIf { note.version.sameAudio(it.version) } ?: error("${note.fileName} changed or is gone")
        put(now.fileName, source, now.audio, previous)
        recentWrites.completed(AudioWork(treeUri).key(now.fileName), source.length(), System.currentTimeMillis())
    }

    /**
     * Puts [source] into the audio folder as [name], over [existing] if that is given, so that no failure leaves a damaged file
     * behind for good:
     *  1. The content is first written to a sidecar next to it ("<name>.<start of its SHA-256>.part") and read back. If that
     *     fails (full disk, provider error), nothing else was touched.
     *  2. Then the file itself is written and read back; after that the sidecar is removed.
     * If the app dies in step 2, the next listing ([rootEntries]) finds the sidecar, sees by its name that it is complete, and
     * finishes the job. A failed write in step 2 puts [previous] back when there is one (without a sidecar, a private copy of the
     * current content made before the write), otherwise the sidecar stays for the
     * next listing. The file keeps its place in the folder (same document, same name) throughout, so nothing that looks at the
     * folder meanwhile (the Drive sync) takes the recording for deleted.
     */
    fun put(name: String, source: java.io.File, existing: DocumentFile? = find(name), previous: java.io.File? = null): DocumentFile =
        synchronized(WRITING) {
            val dir = root ?: error("No audio folder")
            val wanted = sha256(source.inputStream())
            fun complete(f: DocumentFile) = (resolver.openInputStream(f.uri) ?: error("Cannot read $name")).let { sha256(it) }.contentEquals(wanted)
            fun write(f: DocumentFile, from: java.io.File) =
                resolver.openOutputStream(f.uri, "wt")?.use { out -> from.inputStream().use { it.copyTo(out) } } ?: error("Cannot write $name")

            val sideName = transfer.sidecar(name, hex(wanted))
            entries().filter { it.isFile && it.name == sideName }.forEach { it.file.delete() }   // left from an earlier attempt
            // Where the provider cannot keep such a file (or changes its name, so it would not be recognized later), go without.
            val side = runCatching { dir.createFile("application/octet-stream", sideName) }.getOrNull()
                ?.let { if (it.name == sideName) it else null.also { _ -> it.delete() } }
            if (side != null) {
                try {
                    write(side, source)
                    if (!complete(side)) error("Writing $name did not complete.")
                } catch (e: Exception) {
                    runCatching { side.delete() }
                    throw e   // the file itself was not touched
                }
            }

            // Without a sidecar nothing would be left to fall back on if the write below fails halfway (a Drive download that breaks
            // off, a full disk): the current content is first copied into the app's own storage, to be put back then and kept if
            // putting it back fails too. The caller's [previous] is a temporary file that is deleted when the edit ends, so it is
            // copied as well, before the write: after a failed write (often a full disk) making that copy may no longer work.
            // The write stops here when the copy cannot be made: the file itself was not touched yet.
            val saved = if (side == null && existing != null) {
                if (previous != null) keepFile(previous, name) else keepCopy(existing, name)
            } else null
            val fallback = saved ?: previous
            var rescue = false   // the private copy is the only good version left: it stays
            try {
                val mime = if (name.endsWith(".txt", true)) "text/plain" else "application/octet-stream"
                val target = existing ?: dir.createFile(mime, name) ?: run { side?.delete(); error("Cannot create $name") }
                // No answer about the name is no proof of another one.
                if (existing == null && target.name.let { it != null && it != name }) {
                    side?.delete()
                    target.delete()
                    error("Name already taken: $name")
                }
                try {
                    write(target, source)
                    if (!complete(target)) error("Writing $name did not complete.")
                } catch (e: Exception) {
                    // Put back only counts once the file reads back as what it held before.
                    val back = fallback != null && runCatching {
                        write(target, fallback)
                        (resolver.openInputStream(target.uri) ?: error("Cannot read $name")).let { sha256(it) }.contentEquals(sha256(fallback.inputStream()))
                    }.getOrDefault(false)
                    if (!back && saved != null) {
                        // The private copy is the only good version left: it stays in the app's own storage.
                        rescue = true
                        android.util.Log.w("Jotter", "Replacing $name failed and so did putting it back; its previous content is kept at ${saved.path}")
                    }
                    // With a sidecar the new content is complete next to the file, and the next listing finishes the job.
                    if (back || (existing == null && side == null)) {
                        runCatching { side?.delete() }
                        if (existing == null) runCatching { target.delete() }
                    }
                    throw e
                }
                runCatching { side?.delete() }
                target
            } finally {
                if (!rescue) saved?.delete()
            }
        }

    /**
     * A private copy of [file] in the app's own storage (not the cache, which the system may clear), to put back when replacing
     * it fails halfway. It is removed once the file is written, or put back and checked.
     */
    private fun keepFile(file: java.io.File, name: String): java.io.File {
        val copy = rescueFile(name)
        try {
            file.inputStream().use { input -> copy.outputStream().use { input.copyTo(it) } }
            return copy
        } catch (e: Exception) {
            copy.delete()
            throw IllegalStateException("Cannot keep a copy of $name before replacing it", e)
        }
    }

    private fun rescueFile(name: String): java.io.File {
        val dir = java.io.File(context.filesDir, "rescue").apply { mkdirs() }
        return java.io.File(dir, System.currentTimeMillis().toString() + "-" + name.replace(Regex("[^A-Za-z0-9._ -]"), "_"))
    }

    private fun keepCopy(file: DocumentFile, name: String): java.io.File {
        val copy = rescueFile(name)
        try {
            (resolver.openInputStream(file.uri) ?: error("Cannot read $name")).use { input -> copy.outputStream().use { input.copyTo(it) } }
            return copy
        } catch (e: Exception) {
            copy.delete()
            throw IllegalStateException("Cannot keep a copy of $name before replacing it", e)
        }
    }

    /** The folder's entries, after a write that was interrupted has been finished (see [put]). */
    private fun rootEntries(listing: Listing = Listing.Any): List<Entry> {
        val first = entries(listing)
        if (first.none { it.isFile && transfer.interrupted(it.name) != null }) return first
        return synchronized(WRITING) {   // waits for a write that is under way: its sidecar is gone afterwards
            val entries = entries(listing)
            var changed = false
            for (side in entries) {
                if (!side.isFile) continue
                val (name, mark) = transfer.interrupted(side.name) ?: continue
                runCatching {
                    val digest = (resolver.openInputStream(side.file.uri) ?: return@runCatching).let { sha256(it) }
                    val target = entries.firstOrNull { it.isFile && it.name == name }
                    if (!hex(digest).startsWith(mark, ignoreCase = true)) {
                        side.file.delete()   // incomplete itself: the write stopped before the file was touched
                    } else if (target == null) {
                        side.file.renameTo(name)   // complete, and the file was not created yet
                    } else {
                        val same = resolver.openInputStream(target.file.uri)?.let { sha256(it) }.contentEquals(digest)
                        if (!same) {
                            resolver.openInputStream(side.file.uri)?.use { input ->
                                resolver.openOutputStream(target.file.uri, "wt")?.use { input.copyTo(it) }
                            } ?: return@runCatching
                            if (!resolver.openInputStream(target.file.uri)?.let { sha256(it) }.contentEquals(digest)) return@runCatching
                        }
                        side.file.delete()
                    }
                    changed = true
                }.onFailure { android.util.Log.w("Jotter", "Finishing an interrupted write failed: ${it.message}") }
            }
            if (changed) entries(listing) else entries
        }
    }

    private fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02X".format(it) }

    private fun sha256(input: java.io.InputStream): ByteArray = input.use { AudioEdits.digest(it) }

    /**
     * Deletes audio files directly inside the "Backup" folder whose copy is older than the period (file modified time = when the copy
     * was made), and recordings and transcripts in the "Replaced" folder (local versions that lost against a newer one from Google
     * Drive) after the same period. Returns how many were removed.
     */
    fun pruneBackups(value: Int, unit: String, nowMillis: Long = System.currentTimeMillis(), keep: (String) -> Boolean = { false }): Int {
        var removed = 0
        val replaced = entries().firstOrNull { !it.isFile && it.name == REPLACED_FOLDER }?.file
        for ((dir, texts) in listOf(backupDir() to false, replaced to true)) {
            for (e in entries(dir)) {   // one query for the folder instead of three per file
                try {
                    val ext = e.name.substringAfterLast('.', "").lowercase()
                    if (!e.isFile || (ext !in AUDIO_EXTENSIONS && !(texts && ext == "txt"))) continue
                    if (BackupPrune.isOld(e.modified, value, unit, nowMillis) && !keep(e.name) && e.file.delete()) removed++
                } catch (_: Exception) { }
            }
        }
        return removed
    }

    /**
     * Brings a new recording into the audio folder as "<baseName>.<ext>" from [source]; it is complete when this returns (see
     * [stillWritten]). It is written under the name of a sidecar first (as in [put]), read back, and only then given its
     * name, so the folder never holds a recording that is cut off, also when the app ends in the middle of the write: the next
     * listing ([rootEntries]) removes a sidecar that is not complete and names one that is. Where the provider cannot do that,
     * [put] writes the file. When this returns the caller gives up the copy it came from, and for a recording of the watch tells
     * the watch, which deletes its own. Anything else throws.
     */
    fun createAudio(baseName: String, ext: String, source: java.io.File) {
        val name = "$baseName.$ext"
        synchronized(WRITING) {
            val dir = root ?: error("No audio folder")
            val wanted = sha256(source.inputStream())
            val sideName = transfer.sidecar(name, hex(wanted))
            // A sidecar under another name than asked for (the provider changes it, or one is left from an earlier attempt)
            // would not be recognized later: [put] takes over, which also clears what is left.
            val side = runCatching { dir.createFile("application/octet-stream", sideName) }.getOrNull()
                ?.let { if (it.name == sideName) it else null.also { _ -> it.delete() } }
            var named = false
            if (side != null) {
                try {
                    resolver.openOutputStream(side.uri, "wt")?.use { out -> source.inputStream().use { it.copyTo(out) } } ?: error("Cannot write $name")
                    val written = sha256(resolver.openInputStream(side.uri) ?: error("Cannot read $name"))
                    if (!written.contentEquals(wanted)) error("Writing $name did not complete.")
                } catch (e: Exception) {
                    runCatching { side.delete() }
                    throw e   // nothing with the name of a recording was created
                }
                named = runCatching { side.renameTo(name) }.getOrDefault(false)
                if (!named) runCatching { side.delete() }
            }
            if (!named) put(name, source, existing = null)
        }
        recentWrites.completed(AudioWork(treeUri).key(name), source.length(), System.currentTimeMillis())
    }

    /** Recently changed recordings from elsewhere wait until the writer has finished. */
    fun stillWritten(notes: List<Note>): Set<String> {
        val now = System.currentTimeMillis()
        val work = AudioWork(treeUri)
        return notes.filter { !it.named && recentWrites.settling(work.key(it.fileName), it.size, it.modifiedAt, now) }
            .mapTo(HashSet()) { it.baseName }
    }

    /**
     * The base name under which the folder already holds exactly the content of [source], among the recordings whose name begins
     * with [stem]; null when it does not. That is the case after the app ended between storing a recording and noting that it
     * is stored: what brought it brings it again, and it must not become a second note. Compared by size first, then by content.
     */
    fun holding(source: java.io.File, ext: String, stem: String): String? {
        val size = source.length()
        val alike = rootEntries().filter { it.isFile && it.size == size && it.name.startsWith(stem) && it.name.endsWith(".$ext") }
        if (alike.isEmpty()) return null
        val wanted = sha256(source.inputStream())
        return alike.firstOrNull { e ->
            runCatching { resolver.openInputStream(e.file.uri)?.let { sha256(it) }.contentEquals(wanted) }.getOrDefault(false)
        }?.name?.dropLast(ext.length + 1)
    }

    /** All base names in the folder, for the counter rule. */
    fun existingBaseNames(): List<String> = entries().mapNotNull { entry ->
        if (entry.isFile) transfer.reservedBase(entry.name) else null
    }   // names only: no file type or time queries

    fun fallbackTime(note: Note): LocalDateTime =
        LocalDateTime.ofInstant(Instant.ofEpochMilli(if (note.modifiedAt > 0) note.modifiedAt else System.currentTimeMillis()), ZoneId.systemDefault())

    companion object {
        /** Every rename of a recording in the audio folder, by the app or the Drive sync. */
        val trail = NoteTrail()

        /**
         * Held while a recording is looked up and gets its name or its transcript, by hand or at the end of its transcription:
         * otherwise one of the two would write under a name the other has just changed.
         */
        val NAMING = Any()

        const val BACKUP_FOLDER = "Backup"
        const val REPLACED_FOLDER = "Replaced"
        const val TRASH_FOLDER = "Recently deleted"
        const val NOMEDIA = ".nomedia"
        /** One write into the folder at a time, in the whole app (also against the listing that finishes an interrupted one). */
        private val WRITING = Any()
        /** How long after its last change an unnamed recording written by something else may still be growing. */
        const val SETTLE_MS = 3_000L
        private val recentWrites = AudioWork.RecentWrites(SETTLE_MS)

        private fun incomplete(c: android.database.Cursor) =
            c.extras?.getString(DocumentsContract.EXTRA_ERROR) != null || c.extras?.getBoolean(DocumentsContract.EXTRA_LOADING) == true

        /** Throws when [dir] cannot be listed. DocumentFile.listFiles gives an empty list then. */
        fun checkReadable(context: Context, dir: DocumentFile) {
            val children = DocumentsContract.buildChildDocumentsUriUsingTree(dir.uri, DocumentsContract.getDocumentId(dir.uri))
            val read = context.contentResolver.query(children, arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID), null, null, null)?.use { !incomplete(it) }
            check(read == true) { "Cannot read the folder" }
        }

        val AUDIO_EXTENSIONS = setOf("m4a", "mp3", "wav", "ogg", "opus", "aac", "flac", "amr", "3gp", "mp4")
    }
}
