package app.jotter.data

import android.content.Context
import android.net.Uri
import androidx.documentfile.provider.DocumentFile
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
            each(context, from, to) { file, target, there ->
                val name = file.name
                if (name != null && there == null) made += copyInto(context, file, target, name)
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
        var left = 0
        each(context, from, to) { file, target, there ->
            val name = file.name
            if (name == null) left++
            else {
                val copy = there ?: copyInto(context, file, target, name)
                if (same(context, file, copy) && file.delete()) moved++ else left++
            }
        }
        return Result(moved, left)
    }

    /** Calls [use] for each file that belongs to Jotter, with the folder it goes to and the file of that name there, if any. */
    private fun each(context: Context, from: String, to: String, use: (file: DocumentFile, target: DocumentFile, there: DocumentFile?) -> Unit) {
        val source = folder(context, from)
        val target = folder(context, to)
        val files = source.listFiles()
        val there = target.listFiles().associateBy { it.name }
        val recordings = files.filter { it.isFile && it.name.orEmpty().substringAfterLast('.', "").lowercase() in NoteStore.AUDIO_EXTENSIONS }
        val names = recordings.mapTo(HashSet()) { it.name!!.substringBeforeLast('.').lowercase() }
        // A transcript goes only with its recording, and before it: a recording never stands there without its text.
        val transcripts = files.filter { it.isFile && it.name.orEmpty().endsWith(".txt", true) && it.name!!.dropLast(4).lowercase() in names }
        for (file in transcripts + recordings) use(file, target, there[file.name])
        for (dir in files) {
            val name = dir.name
            if (!dir.isDirectory || name !in setOf(NoteStore.BACKUP_FOLDER, NoteStore.REPLACED_FOLDER, NoteStore.TRASH_FOLDER)) continue
            val into = there[name] ?: target.createDirectory(name!!) ?: error("Cannot create $name")
            val inside = into.listFiles().associateBy { it.name }
            for (file in dir.listFiles()) if (file.isFile) use(file, into, inside[file.name])
        }
    }

    private fun folder(context: Context, uri: String) =
        DocumentFile.fromTreeUri(context, Uri.parse(uri))?.takeIf { AppStorage.isAppStorage(context, uri) || it.canRead() && it.canWrite() }
            ?: error("Cannot open the folder")

    private fun copyInto(context: Context, file: DocumentFile, target: DocumentFile, name: String): DocumentFile {
        val copy = target.createFile("application/octet-stream", name) ?: error("Cannot create $name")
        try {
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
