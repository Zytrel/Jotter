package app.jotter.data

import android.content.Context
import android.database.Cursor
import android.database.MatrixCursor
import android.net.Uri
import android.os.CancellationSignal
import android.os.ParcelFileDescriptor
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import android.provider.DocumentsContract.Root
import android.provider.DocumentsProvider
import app.jotter.R
import java.io.File
import java.io.FileNotFoundException

/**
 * The app's own storage as a document folder: the default place for recordings. Offering it as a document provider lets
 * everything that works with a chosen folder work with it unchanged, and the files show in Android's file manager.
 */
class AppStorage : DocumentsProvider() {
    private fun root(): File = folder(context!!)

    /** The file behind [id], which is its path below the root; never one outside of it. */
    private fun file(id: String): File {
        val base = root().canonicalFile
        val file = File(base, id.removePrefix(ROOT).removePrefix("/")).canonicalFile
        if (file != base && !file.path.startsWith(base.path + File.separator)) throw FileNotFoundException(id)
        return file
    }

    private fun id(file: File): String {
        val path = file.canonicalFile.toRelativeString(root().canonicalFile)
        return if (path.isEmpty()) ROOT else "$ROOT/$path"
    }

    private fun add(cursor: MatrixCursor, file: File) {
        val flags = if (file.isDirectory) Document.FLAG_DIR_SUPPORTS_CREATE or Document.FLAG_SUPPORTS_DELETE
        else Document.FLAG_SUPPORTS_WRITE or Document.FLAG_SUPPORTS_DELETE or Document.FLAG_SUPPORTS_RENAME
        val mime = when {
            file.isDirectory -> Document.MIME_TYPE_DIR
            else -> android.webkit.MimeTypeMap.getSingleton().getMimeTypeFromExtension(file.extension.lowercase()) ?: "application/octet-stream"
        }
        val row = cursor.newRow()
        for (column in cursor.columnNames) row.add(
            column,
            when (column) {
                Document.COLUMN_DOCUMENT_ID -> id(file)
                Document.COLUMN_DISPLAY_NAME -> file.name
                Document.COLUMN_MIME_TYPE -> mime
                Document.COLUMN_SIZE -> file.length()
                Document.COLUMN_LAST_MODIFIED -> file.lastModified()
                Document.COLUMN_FLAGS -> flags
                else -> null
            },
        )
    }

    override fun onCreate() = true

    override fun queryRoots(projection: Array<out String>?): Cursor = MatrixCursor(
        arrayOf(Root.COLUMN_ROOT_ID, Root.COLUMN_DOCUMENT_ID, Root.COLUMN_TITLE, Root.COLUMN_ICON, Root.COLUMN_FLAGS),
    ).apply {
        newRow().add(ROOT).add(ROOT).add(context!!.getString(R.string.app_name)).add(R.mipmap.ic_launcher).add(Root.FLAG_SUPPORTS_IS_CHILD)
    }

    override fun queryDocument(documentId: String, projection: Array<out String>?): Cursor {
        val file = file(documentId)
        if (!file.exists()) throw FileNotFoundException(documentId)
        return MatrixCursor(projection ?: COLUMNS).also { add(it, file) }
    }

    override fun queryChildDocuments(parentDocumentId: String, projection: Array<out String>?, sortOrder: String?): Cursor {
        // Without an answer from the storage this fails: an empty folder would look as if everything had been deleted.
        val files = file(parentDocumentId).listFiles() ?: throw FileNotFoundException("Cannot read $parentDocumentId")
        return MatrixCursor(projection ?: COLUMNS).also { cursor -> files.forEach { add(cursor, it) } }
    }

    override fun openDocument(documentId: String, mode: String, signal: CancellationSignal?): ParcelFileDescriptor =
        ParcelFileDescriptor.open(file(documentId), ParcelFileDescriptor.parseMode(mode))

    override fun isChildDocument(parentDocumentId: String, documentId: String): Boolean =
        runCatching { file(documentId).path.startsWith(file(parentDocumentId).path + File.separator) }.getOrDefault(false)

    override fun createDocument(parentDocumentId: String, mimeType: String, displayName: String): String {
        val parent = file(parentDocumentId)
        val name = displayName.replace('/', '_')
        val dot = name.lastIndexOf('.').takeIf { it > 0 } ?: name.length
        var target = File(parent, name)
        var i = 1
        while (target.exists()) target = File(parent, "${name.substring(0, dot)} (${i++})${name.substring(dot)}")
        val made = if (mimeType == Document.MIME_TYPE_DIR) target.mkdir() else target.createNewFile()
        if (!made) throw IllegalStateException("Cannot create $name")
        return id(target)
    }

    override fun renameDocument(documentId: String, displayName: String): String {
        val file = file(documentId)
        val target = File(file.parentFile, displayName.replace('/', '_'))
        if (target.exists() || !file.renameTo(target)) throw IllegalStateException("Cannot rename ${file.name}")
        return id(target)
    }

    override fun deleteDocument(documentId: String) {
        val file = file(documentId)
        check(documentId != ROOT && file.deleteRecursively()) { "Cannot delete ${file.name}" }
    }

    companion object {
        private const val ROOT = "notes"
        private val COLUMNS = arrayOf(
            Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE,
            Document.COLUMN_LAST_MODIFIED, Document.COLUMN_FLAGS,
        )

        private fun authority(context: Context) = "${context.packageName}.notes"

        fun uri(context: Context): String = DocumentsContract.buildTreeDocumentUri(authority(context), ROOT).toString()

        /** Fails while the shared storage is not there, instead of showing an empty folder: a sync could take that for deleted recordings. */
        private fun folder(context: Context) =
            File(context.getExternalFilesDir(null) ?: throw FileNotFoundException("Storage is not available"), "Notes").apply { mkdirs() }

        /** Gives a file that was copied here the time of the one it was copied from: Android's document access cannot set it. */
        fun setTime(context: Context, document: Uri, millis: Long) {
            if (millis <= 0) return
            val id = DocumentsContract.getDocumentId(document)
            if (id.startsWith("$ROOT/") && ".." !in id.split('/')) File(folder(context), id.removePrefix("$ROOT/")).setLastModified(millis)
        }

        fun isAppStorage(context: Context, folderUri: String) = Uri.parse(folderUri).authority == authority(context)
    }
}
