package app.jotter.core

import java.io.InputStream
import java.security.MessageDigest

/** Audio work belongs to one folder. Neither names nor the provider's size and time are globally unique. */
class AudioWork(folder: String) {
    private val prefix = "${folder.length}:$folder/"

    fun key(file: String) = prefix + file

    /** Whether [key] was made by [key] for a file of this folder. */
    fun owns(key: String) = key.startsWith(prefix)

    fun stamp(file: String, size: Long, modified: Long) = "${key(file)}|$size|$modified"

    /** A verified write may skip the settling delay, but only in its own folder and only for that short interval. */
    class RecentWrites(private val settleMs: Long) {
        private data class Write(val size: Long, val at: Long)
        private val writes = mutableMapOf<String, Write>()

        @Synchronized fun completed(key: String, size: Long, now: Long) {
            writes.entries.removeAll { now - it.value.at !in 0..settleMs }
            writes[key] = Write(size, now)
        }

        @Synchronized fun settling(key: String, size: Long, modified: Long, now: Long): Boolean {
            if (now - modified !in 0..settleMs) return false
            val write = writes[key] ?: return true
            return now - write.at !in 0..settleMs || modified > write.at || size != write.size
        }
    }

    /** A listing must not prune a different folder. Old size/time-only flags have no safe file association. */
    fun obsolete(saved: Map<String, *>, files: Sequence<String>): Set<String> {
        val gone = saved.filter { (key, value) -> owns(key) || value is Boolean }.keys.toMutableSet()
        if (gone.isNotEmpty()) files.forEach { gone.remove(key(it)) }
        return gone
    }

    /** Partial metadata can still invalidate a loaded player or analysis, even when it cannot identify a cache entry. */
    data class Revision(val extension: String, val size: Long, val modified: Long) {
        val cacheVersion get() = AudioWork.version(extension, size, modified)
    }

    companion object {
        /**
         * What a listing of the folder tells about the audio of a recording: the same audio keeps it when the note is renamed, an edit
         * or a new download changes it. Two recordings can still have the same one, see [recording]. Null when the folder gives no size or time for the file: then nothing says which audio it is, and what was
         * measured is not remembered (every such recording would share one entry).
         */
        fun version(extension: String, size: Long, modified: Long): String? =
            if (size <= 0L || modified <= 0L) null else "${extension.lowercase()}-$size-$modified"

        /**
         * Tells one recording from all others: its [version] together with a digest of parts of its content ([input], which is
         * closed): all of a small file, and [SAMPLES] pieces spread over a larger one, so that a long recording is told apart
         * without reading it all.
         */
        fun recording(version: String, input: InputStream): String = input.use {
            val size = version.split('-')[1].toLong()
            val sha = MessageDigest.getInstance("SHA-256")
            val buffer = ByteArray(SAMPLE_SIZE)
            var at = 0L
            for (i in 0 until SAMPLES) {
                val start = if (size <= SAMPLES * SAMPLE_SIZE) i.toLong() * SAMPLE_SIZE else (size - SAMPLE_SIZE) * i / (SAMPLES - 1)
                while (at < start) {
                    val skipped = it.skip(start - at)
                    if (skipped > 0) at += skipped else if (it.read() >= 0) at++ else break
                }
                var filled = 0
                while (filled < SAMPLE_SIZE) {
                    val n = it.read(buffer, filled, SAMPLE_SIZE - filled)
                    if (n < 0) break
                    filled += n
                }
                sha.update(buffer, 0, filled)
                at += filled
            }
            version + "-" + sha.digest().take(8).joinToString("") { b -> "%02x".format(b) }
        }

        /** The [version] in what [recording] gave. */
        fun versionOf(recording: String) = recording.substringBeforeLast('-', "")

        /**
         * Which of the [remembered] recordings are not among those with these [versions] (one for each recording there is). With more
         * remembered of one version than there are, one of them is gone, and only the content could say which: then it is all of them.
         */
        fun gone(remembered: Collection<String>, versions: Collection<String>): Set<String> {
            val there = versions.groupingBy { it }.eachCount()
            return remembered.toSet().groupBy(::versionOf).filter { (version, all) -> all.size > (there[version] ?: 0) }.values.flatten().toSet()
        }

        private const val SAMPLES = 16
        private const val SAMPLE_SIZE = 4096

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
