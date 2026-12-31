package app.jotter.core

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.File

/**
 * Remembers the loudness outline of recordings (the waveform in the player) in small files in [dir], so opening a note again
 * does not decode the whole recording once more. An entry belongs to a stamp that changes when the audio does and that a rename
 * keeps ([AudioWork.version]). The store stays small: at most [max] entries, the ones used longest ago go
 * first, and [keepOnly] drops those of recordings that are gone.
 */
class PeakStore(private val dir: File, private val max: Int = 2000, private val clock: () -> Long = System::currentTimeMillis) {
    private fun fileOf(stamp: String, slices: Int) =
        File(dir, stamp.map { if (it.isLetterOrDigit() || it == '-' || it == '_') it else '_' }.joinToString("") + "." + slices + ENDING)

    /** The outline remembered for [stamp] in [slices] slices; null when there is none (or it cannot be read: it is measured again). */
    @Synchronized
    fun read(stamp: String, slices: Int): FloatArray? {
        val file = fileOf(stamp, slices)
        if (!file.isFile) return null
        return try {
            val peaks = DataInputStream(file.inputStream().buffered()).use { input ->
                if (input.readInt() != MAGIC || input.readInt() != slices) return null
                FloatArray(slices) { input.readFloat() }
            }
            file.setLastModified(clock())   // used now: it is not the next to go
            peaks
        } catch (e: java.io.IOException) {
            null
        }
    }

    @Synchronized
    fun write(stamp: String, peaks: FloatArray) {
        try {
            dir.mkdirs()
            val file = fileOf(stamp, peaks.size)
            val next = File(dir, file.name + ".tmp")
            DataOutputStream(next.outputStream().buffered()).use { out ->
                out.writeInt(MAGIC)
                out.writeInt(peaks.size)
                peaks.forEach(out::writeFloat)
            }
            if (!next.renameTo(file)) { file.delete(); if (!next.renameTo(file)) next.delete() }
            file.setLastModified(clock())
            val entries = entries()
            if (entries.size > max) entries.sortedBy { it.lastModified() }.take(entries.size - max).forEach { it.delete() }
        } catch (e: java.io.IOException) {
            // Only a cache: the outline is measured again next time.
        }
    }

    /**
     * Drops the entries of recordings that are gone or have changed, and what was left half written; [stamps] are those of the
     * recordings there are now.
     */
    @Synchronized
    fun keepOnly(stamps: Collection<String>) {
        val wanted = stamps.mapTo(HashSet()) { fileOf(it, 0).name.substringBeforeLast(".0$ENDING") }
        for (f in entries()) if (f.name.removeSuffix(ENDING).substringBeforeLast('.') !in wanted) f.delete()
        dir.listFiles { f -> f.name.endsWith("$ENDING.tmp") }?.forEach { it.delete() }
    }

    private fun entries(): List<File> = dir.listFiles { f -> f.isFile && f.name.endsWith(ENDING) }?.toList() ?: emptyList()

    private companion object {
        const val ENDING = ".peaks"
        const val MAGIC = 0x4A504B32   // "JPK2"; a new number when the way the outline is measured changes
    }
}
