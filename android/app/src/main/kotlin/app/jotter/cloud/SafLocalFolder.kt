package app.jotter.cloud

import android.content.Context
import androidx.documentfile.provider.DocumentFile
import app.jotter.core.DriveSyncRules
import app.jotter.core.LocalFile
import app.jotter.core.LocalFolder
import app.jotter.data.AudioEditor
import app.jotter.data.NoteStore
import java.io.File
import java.io.InputStream
import java.io.OutputStream

/** The audio folder (Storage Access Framework) as the Drive sync sees it. Removals follow the "Recently deleted" setting. */
class SafLocalFolder(private val context: Context, private val store: NoteStore, private val toTrash: Boolean) : LocalFolder {
    private fun stamp(f: DocumentFile, name: String) = LocalFile(name, f.length(), f.lastModified())

    override fun list(): List<LocalFile> =
        store.files().filter { (_, name) -> DriveSyncRules.isSupported(name) }.map { (f, name) -> stamp(f, name) }

    override fun stat(name: String): LocalFile? = store.find(name)?.let { stamp(it, name) }

    override fun open(name: String): InputStream =
        context.contentResolver.openInputStream((store.find(name) ?: error("$name is gone")).uri) ?: error("Cannot read $name")

    override fun write(name: String, mime: String, writer: (OutputStream) -> Unit): LocalFile {
        // Downloaded to a private temp file first: a broken download must never leave a half-written recording behind.
        val tmp = File.createTempFile("drive-", ".part", context.cacheDir)
        try {
            tmp.outputStream().use(writer)
            val existing = store.find(name)
            val target = existing ?: store.createFile(mime, name) ?: error("Cannot create $name")
            try {
                context.contentResolver.openOutputStream(target.uri, "wt")?.use { out -> tmp.inputStream().use { it.copyTo(out) } } ?: error("Cannot write $name")
            } catch (e: Exception) {
                if (existing == null) target.delete()
                throw e
            }
        } finally {
            tmp.delete()
        }
        return stat(name) ?: error("$name vanished after writing")
    }

    override fun rename(from: String, to: String): LocalFile? {
        if (store.find(to) != null) return null
        val f = store.find(from) ?: return null
        return if (f.renameTo(to)) stat(to) else null
    }

    override fun remove(name: String) {
        store.find(name)?.let { store.removeFile(it, toTrash) }
    }

    override fun keepReplaced(name: String) {
        store.find(name)?.let { runCatching { store.keepReplaced(it) } }
    }

    /** The mark of a recording Jotter edited here, so the Windows app shows the same state; unknown or unreadable: none. */
    override fun audioMark(name: String): String? = runCatching { AudioEditor(context, store).markOf(name) }.getOrNull()
}
