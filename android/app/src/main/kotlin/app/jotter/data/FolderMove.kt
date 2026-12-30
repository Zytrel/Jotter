package app.jotter.data

import android.content.Context
import android.net.Uri
import androidx.documentfile.provider.DocumentFile
import app.jotter.core.NoteTransfer
import java.security.MessageDigest

/**
 * Moves what belongs to Jotter from one audio folder into another: the recordings, their transcripts and the folders Backup,
 * Replaced and Recently deleted. Other files stay where they are. In two steps, so that at no time a recording is missing in the
 * folder that is in use: [copy], then the app changes over, then [finish] removes the old files.
 */
object FolderMove {
    /** [left]: files that stayed because of their name or because they could not be removed. */
    class Result(val moved: Int, val left: Int)

    /** Copies everything that is not in [to] yet, each copy read back. When that fails, the copies made so far are removed again. */
    fun copy(context: Context, from: String, to: String) {
        val made = ArrayList<DocumentFile>()
        try {
            each(context, from, to) { name, file, target, there ->
                if (there == null) made += copyInto(context, file, target, name)
            }
        } catch (e: Exception) {
            made.forEach { runCatching { it.delete() } }
            throw e
        }
    }

    /**
     * Removes from [from] every file that is in [to] with the same content; what arrived after [copy] is copied first. A file
     * whose name is taken by something else there stays.
     */
    fun finish(context: Context, from: String, to: String): Result {
        var moved = 0
        var failed = 0
        val conflicts = each(context, from, to) { name, file, target, there ->
            // Existing copies were verified together before removing any part of this note.
            if (there == null) copyInto(context, file, target, name)
            if (file.delete()) moved++ else failed++
        }
        return Result(moved, conflicts + failed)
    }

    /** Calls [use] for each file that belongs to Jotter, with the folder it goes to and the file of that name there, if any. */
    private fun each(context: Context, from: String, to: String, use: (String, DocumentFile, DocumentFile, DocumentFile?) -> Unit): Int {
        val source = folder(context, from)
        val target = folder(context, to)
        check(source.uri != target.uri) { "Source and destination are the same folder" }
        val transfer = NoteTransfer(NoteStore.AUDIO_EXTENSIONS)
        fun entries(dir: DocumentFile) = dir.listFiles().associateBy { it.name ?: error("Missing file name") }
        fun visit(files: Map<String, DocumentFile>, into: DocumentFile, there: Map<String, DocumentFile>, inside: Boolean): Int {
            val names = files.filterValues { it.isFile }.keys.toList()
            return transfer.visit(names, there.keys, inside, same = { name ->
                val old = files.getValue(name)
                val copy = there.getValue(name)
                copy.isFile && old.uri != copy.uri && same(context, old, copy)
            }) { name -> use(name, files.getValue(name), into, there[name]) }
        }
        val files = entries(source)
        val there = entries(target)
        var left = visit(files, target, there, false)
        for (name in listOf(NoteStore.BACKUP_FOLDER, NoteStore.REPLACED_FOLDER, NoteStore.TRASH_FOLDER)) {
            val dir = files[name]?.takeIf { it.isDirectory } ?: continue
            val into = there[name] ?: target.createDirectory(name) ?: error("Cannot create $name")
            check(into.isDirectory) { "Cannot open $name" }
            left += visit(entries(dir), into, entries(into), true)
        }
        return left
    }

    private fun folder(context: Context, uri: String) =
        DocumentFile.fromTreeUri(context, Uri.parse(uri))?.takeIf { AppStorage.isAppStorage(context, uri) || it.canRead() && it.canWrite() }
            ?: error("Cannot open the folder")

    private fun copyInto(context: Context, file: DocumentFile, target: DocumentFile, name: String): DocumentFile {
        val copy = target.createFile("application/octet-stream", name) ?: error("Cannot create $name")
        try {
            check(copy.name == name) { "Name already taken: $name" }
            val input = context.contentResolver.openInputStream(file.uri) ?: error("Cannot read $name")
            input.use { (context.contentResolver.openOutputStream(copy.uri) ?: error("Cannot write $name")).use { out -> it.copyTo(out) } }
            check(same(context, file, copy)) { "Copying $name did not complete." }
        } catch (e: Exception) {
            copy.delete()
            throw e
        }
        // The time says which version is newer, and since when a recording is in "Recently deleted".
        if (AppStorage.isAppStorage(context, copy.uri.toString())) AppStorage.setTime(context, copy.uri, file.lastModified())
        return copy
    }

    private fun same(context: Context, a: DocumentFile, b: DocumentFile) = a.length() == b.length() && digest(context, a).contentEquals(digest(context, b))

    private fun digest(context: Context, file: DocumentFile): ByteArray = (context.contentResolver.openInputStream(file.uri) ?: error("Cannot read a file")).use {
        val sha = MessageDigest.getInstance("SHA-256")
        val buffer = ByteArray(1 shl 16)
        while (true) {
            val n = it.read(buffer)
            if (n < 0) break
            sha.update(buffer, 0, n)
        }
        sha.digest()
    }
}
