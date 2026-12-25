package app.jotter.core

/** One recording as the list of the app remembers it between two starts: what the folder listing said about it. */
data class CachedNote(
    val baseName: String,
    val extension: String,
    /** The file's time from the folder listing, epoch millis. */
    val modifiedAt: Long,
    val hasTranscript: Boolean,
    /** Duration and size as they were read from the file; null when they were not read yet. */
    val durationMs: Long? = null,
    val size: Long? = null,
)

/**
 * The list of recordings as it was when the app last read its folder, as text for a small file. The app shows it with its
 * first picture and reads the folder behind it: listing a folder through the storage framework takes a moment, this does not.
 *
 * Plain lines instead of JSON: the file is read on the main thread before the first picture, so it has to be cheap.
 * Line 1 names the format, line 2 the folder, then one line per recording with tabs between the fields and the name last.
 */
object NoteListCache {
    private const val HEADER = "jotter-list 1"
    private const val FIELDS = 6

    /** Recordings whose name holds a line break cannot be kept on a line: they are left out and show once the folder is read. */
    fun encode(folder: String, notes: List<CachedNote>): String {
        val out = StringBuilder(notes.size * 64 + folder.length + 32)
        out.append(HEADER).append('\n').append(folder.replace("\n", "")).append('\n')
        for (n in notes) {
            if (n.baseName.any { it == '\n' || it == '\r' } || n.extension.any { it == '\n' || it == '\r' || it == '\t' }) continue
            out.append(n.modifiedAt).append('\t')
                .append(n.durationMs ?: -1L).append('\t')
                .append(n.size ?: -1L).append('\t')
                .append(if (n.hasTranscript) '1' else '0').append('\t')
                .append(n.extension).append('\t')
                .append(n.baseName).append('\n')
        }
        return out.toString()
    }

    /**
     * Null when there is nothing to show: no file, a file of another format (after an update), a list of another [folder], or
     * a damaged file. A damaged line only loses its own recording until the folder is read.
     */
    fun decode(text: String?, folder: String): List<CachedNote>? {
        if (text.isNullOrEmpty()) return null
        val lines = text.split('\n')
        if (lines.size < 2 || lines[0] != HEADER || lines[1] != folder) return null
        // The last line ends with a line break too: a file that was cut off in the middle of a line is missing it.
        if (lines.last().isNotEmpty()) return null
        val out = ArrayList<CachedNote>(lines.size - 2)
        val seen = HashSet<String>()
        for (i in 2 until lines.size - 1) {
            val parts = lines[i].split('\t', limit = FIELDS)
            if (parts.size != FIELDS) continue
            val modified = parts[0].toLongOrNull() ?: continue
            val duration = parts[1].toLongOrNull() ?: continue
            val size = parts[2].toLongOrNull() ?: continue
            val name = parts[5]
            if (name.isEmpty() || parts[4].isEmpty() || !seen.add(name)) continue   // a key twice would break the list
            out += CachedNote(name, parts[4], modified, parts[3] == "1", duration.takeIf { it >= 0 }, size.takeIf { it >= 0 })
        }
        return out
    }
}
