package app.jotter.cloud

import android.content.Context
import app.jotter.core.AudioProps
import app.jotter.core.DriveSyncRules
import app.jotter.core.LocalFile
import app.jotter.core.LocalFolder
import app.jotter.data.AudioEditor
import app.jotter.data.NoteStore
import app.jotter.data.WatchCopies
import java.io.File
import java.io.InputStream
import java.io.OutputStream

/**
 * The audio folder (Storage Access Framework) as the Drive sync sees it. Removals follow the "Recently deleted" setting.
 * One object serves one sync run.
 */
class SafLocalFolder(private val context: Context, private val store: NoteStore, private val toTrash: Boolean, private val keepOriginals: Boolean = false) : LocalFolder {
    // The sync asks for the state of single files many times per run, and every question to the storage framework lists the
    // whole folder: one listing is kept for a moment and dropped whenever this run changes the folder itself.
    private var listing: Map<String, LocalFile>? = null
    private var listedAt = 0L

    private fun files(): Map<String, LocalFile> {
        val now = System.nanoTime()
        listing?.let { if (now - listedAt < FRESH_NS) return it }
        return store.fileStamps().associateBy { it.name }.also { listing = it; listedAt = System.nanoTime() }
    }

    private fun changed() { listing = null }

    override fun list(): List<LocalFile> { changed(); return files().values.filter { DriveSyncRules.isSupported(it.name) } }

    override fun stat(name: String): LocalFile? = files()[name]

    override fun freshStat(name: String): LocalFile? {
        changed()
        return stat(name)
    }

    override fun open(name: String): InputStream =
        context.contentResolver.openInputStream((store.find(name) ?: error("$name is gone")).uri) ?: error("Cannot read $name")

    override fun write(name: String, mime: String, writer: (OutputStream) -> Unit): LocalFile {
        // Downloaded to a private temp file first, then put into the folder so that neither a broken download nor a write that
        // is cut short leaves a damaged recording behind (see NoteStore.put).
        val tmp = File.createTempFile("drive-", ".part", context.cacheDir)
        try {
            tmp.outputStream().use(writer)
            store.put(name, tmp)
        } finally {
            tmp.delete()
            changed()
        }
        return stat(name) ?: error("$name vanished after writing")
    }

    override fun rename(from: String, to: String): LocalFile? {
        changed()
        if (store.find(to) != null) return null
        val f = store.find(from) ?: return null
        val renamed = if (from.endsWith(".txt", true)) f.renameTo(to)
            else NoteStore.trail.rename(store.treeUri, from.substringBeforeLast('.'), to.substringBeforeLast('.')) { f.renameTo(to) }
        changed()
        if (renamed) {
            store.owed.renamed(from, to)
            WatchCopies(context).renamed(store.treeUri, from, to)
        }
        return if (renamed) stat(to) else null
    }

    override fun remove(name: String) = remove(name, deleted = true)

    override fun removeDuplicate(name: String) = remove(name, deleted = false)

    private fun remove(name: String, deleted: Boolean) {
        try {
            store.removeFile(store.find(name) ?: error("Cannot locate $name"), toTrash, deleted)
        } finally { changed() }
    }

    override fun keepReplaced(name: String) {
        store.keepReplaced(store.find(name) ?: error("$name is gone"))
    }

    /** What Jotter did to a recording here (and its original's digest), so the other devices show the same state; unknown or unreadable: none. */
    override fun audioMark(name: String): AudioProps? = runCatching { AudioEditor(context, store).markOf(name) }.getOrNull()

    override val keepsOriginals get() = keepOriginals

    override fun originalOf(name: String): (() -> InputStream)? {
        val copy = runCatching { AudioEditor(context, store).originalFileOf(name) }.getOrNull() ?: return null
        return { context.contentResolver.openInputStream(copy.uri) ?: error("Cannot read ${copy.name}") }
    }

    override fun hasOriginal(origin: String): Boolean = AudioEditor(context, store).hasOriginal(origin)

    override fun adoptOriginal(name: String, origin: String, writer: (OutputStream) -> Unit): Boolean =
        AudioEditor(context, store).adoptOriginal(name, origin, writer)

    private companion object {
        const val FRESH_NS = 1_000_000_000L
    }
}
