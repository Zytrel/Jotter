package app.jotter.core

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.File

/**
 * Remembers the loudness outline of recordings (the waveform in the player) in small files in [dir], so opening a note again
 * does not decode the whole recording once more. An entry belongs to a recording ([AudioWork.recording]): a rename
 * keeps it, an edit does not. The store stays small: at most [max] entries, the ones used longest ago go
 * first, and [keepOnly] drops those of recordings that are gone.
 */
class PeakStore(private val dir: File, private val max: Int = 2000, private val clock: () -> Long = System::currentTimeMillis) {
    private fun fileOf(recording: String, slices: Int) =
        File(dir, recording.map { if (it.isLetterOrDigit() || it == '-' || it == '_') it else '_' }.joinToString("") + "." + slices + ENDING)

    /** The outline remembered for [recording] in [slices] slices; null when there is none (or it cannot be read: it is measured again). */
    @Synchronized
    fun read(recording: String, slices: Int): FloatArray? {
        val file = fileOf(recording, slices)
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
    fun write(recording: String, peaks: FloatArray) {
        try {
            dir.mkdirs()
            val file = fileOf(recording, peaks.size)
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
     * Drops the entries of recordings that are gone or have changed ([AudioWork.gone]), and what was left half written;
     * [versions] are those of the recordings there are now, one for each.
     */
    @Synchronized
    fun keepOnly(versions: Collection<String>) {
        // Called after every reading of the audio folder: one listing, and no question about each file.
        val names = dir.list() ?: return
        fun recordingOf(name: String) = name.removeSuffix(ENDING).substringBeforeLast('.')
        val entries = names.filter { it.endsWith(ENDING) }
        val gone = AudioWork.gone(entries.map(::recordingOf), versions)
        if (gone.isNotEmpty()) for (name in entries) if (recordingOf(name) in gone) File(dir, name).delete()
        for (name in names) if (name.endsWith("$ENDING.tmp")) File(dir, name).delete()
    }

    private fun entries(): List<File> = dir.listFiles { f -> f.isFile && f.name.endsWith(ENDING) }?.toList() ?: emptyList()

    private companion object {
        const val ENDING = ".peaks"
        const val MAGIC = 0x4A504B32   // "JPK2"; a new number when the way the outline is measured changes
    }
}
