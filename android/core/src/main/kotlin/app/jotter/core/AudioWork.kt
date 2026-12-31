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
