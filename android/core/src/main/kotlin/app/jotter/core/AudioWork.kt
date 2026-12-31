package app.jotter.core

/** Audio work belongs to one folder. Neither names nor the provider's size and time are globally unique. */
class AudioWork(folder: String) {
    private val prefix = "${folder.length}:$folder/"

    fun key(file: String) = prefix + file

    fun stamp(file: String, size: Long, modified: Long) = "${key(file)}|$size|$modified"

    /** A listing must not prune a different folder. Old size/time-only flags have no safe file association. */
    fun obsolete(saved: Map<String, *>, files: Sequence<String>): Set<String> {
        val gone = saved.filter { (key, value) -> key.startsWith(prefix) || value is Boolean }.keys.toMutableSet()
        if (gone.isNotEmpty()) files.forEach { gone.remove(key(it)) }
        return gone
    }

    companion object {
        /**
         * Tells one version of a recording from another: the same audio keeps it when the note is renamed, an edit or a new download
         * changes it. Null when the folder gives no size or time for the file: then nothing says which audio it is, and what was
         * measured is not remembered (every such recording would share one entry).
         */
        fun version(extension: String, size: Long, modified: Long): String? =
            if (size <= 0L || modified <= 0L) null else "${extension.lowercase()}-$size-$modified"

        /** A titled recording only gets automatic edits if it still contains the audio sent to the cloud. */
        fun canEdit(named: Boolean, again: Boolean, expected: String?, actual: String) =
            if (expected != null) expected == actual else again || !named

        /** How often an edit that is owed is tried: a file error that passes gets more than one try, a recording that cannot be edited does not hold up every opening. */
        const val TRIES = 3

        /** The digest in what is saved for an edit that is owed: "digest", or "digest|failed tries". */
        fun digestOf(saved: String) = saved.substringBefore('|')

        /** What is saved after one more failed try; null when it was the last one. */
        fun afterFailure(saved: String): String? {
            val failed = (saved.substringAfter('|', "").toIntOrNull() ?: 0) + 1
            return if (failed >= TRIES) null else "${digestOf(saved)}|$failed"
        }
    }
}
