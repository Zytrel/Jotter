package app.jotter.data

import android.content.Context
import android.net.Uri
import androidx.documentfile.provider.DocumentFile
import java.io.InputStream
import java.security.MessageDigest

/**
 * Moves what belongs to Jotter from one audio folder into another: the recordings, their transcripts and the folders Backup,
 * Replaced and Recently deleted. Other files stay where they are. A file is only removed once its copy has been read back and
 * is the same; one whose name is taken by something else in the target stays too.
 */
object FolderMove {
    /** [left]: files that stayed because of their name or because they could not be removed. */
    class Result(val moved: Int, val left: Int)

    fun move(context: Context, from: String, to: String): Result {
        fun folder(uri: String) =
            DocumentFile.fromTreeUri(context, Uri.parse(uri))
                ?.takeIf { AppStorage.isAppStorage(context, uri) || it.canRead() && it.canWrite() } ?: error("Cannot open the folder")
        fun digest(input: InputStream?): ByteArray = (input ?: error("Cannot read a file")).use {
            val sha = MessageDigest.getInstance("SHA-256")
            val buffer = ByteArray(1 shl 16)
            while (true) {
                val n = it.read(buffer)
                if (n < 0) break
                sha.update(buffer, 0, n)
            }
            sha.digest()
        }
        fun read(file: DocumentFile) = context.contentResolver.openInputStream(file.uri)

        var moved = 0
        var left = 0
        /** True when [file] now is in [target] and gone from where it was. */
        fun transfer(file: DocumentFile, target: DocumentFile, there: Map<String?, DocumentFile>): Boolean {
            val name = file.name ?: return false
            var copy = there[name]
            if (copy == null) {
                copy = target.createFile("application/octet-stream", name) ?: error("Cannot create $name")
                try {
                    read(file)!!.use { input -> context.contentResolver.openOutputStream(copy.uri)!!.use { input.copyTo(it) } }
                    check(digest(read(copy)).contentEquals(digest(read(file)))) { "Copying $name did not complete." }
                } catch (e: Exception) {
                    copy.delete()
                    throw e
                }
            } else if (!digest(read(copy)).contentEquals(digest(read(file)))) {
                left++
                return false
            }
            if (file.delete()) moved++ else left++
            return true
        }

        fun walk(source: DocumentFile, target: DocumentFile, top: Boolean) {
            val files = source.listFiles()
            val there = target.listFiles().associateBy { it.name }
            if (top) {
                val transcripts = files.filter { it.isFile && it.name.orEmpty().endsWith(".txt", true) }
                    .associateBy { it.name!!.dropLast(4).lowercase() }
                for (file in files) {
                    val name = file.name ?: continue
                    if (file.isDirectory) {
                        if (name in setOf(NoteStore.BACKUP_FOLDER, NoteStore.REPLACED_FOLDER, NoteStore.TRASH_FOLDER)) {
                            val dir = there[name] ?: target.createDirectory(name) ?: error("Cannot create $name")
                            walk(file, dir, top = false)
                        }
                    } else if (name.substringAfterLast('.', "").lowercase() in NoteStore.AUDIO_EXTENSIONS) {
                        // The transcript goes only with its recording.
                        val text = transcripts[name.substringBeforeLast('.').lowercase()]
                        if (transfer(file, target, there) && text?.exists() == true) transfer(text, target, there)
                    }
                }
            } else {
                for (file in files) if (file.isFile) transfer(file, target, there)
            }
        }
        walk(folder(from), folder(to), top = true)
        return Result(moved, left)
    }
}
