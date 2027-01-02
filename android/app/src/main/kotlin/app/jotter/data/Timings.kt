package app.jotter.data

import android.content.Context
import app.jotter.core.TimedWord
import java.io.File
import java.security.MessageDigest
import kotlin.math.abs

/**
 * When the words of a transcript made on this phone were heard. Kept in the app's own storage under the text itself, so it
 * survives renaming; a transcript from elsewhere has none. The first line is the length of the recording at that time.
 */
object Timings {
    private fun file(context: Context, text: String) = File(
        context.filesDir,
        "timings/" + MessageDigest.getInstance("MD5").digest(text.trim().toByteArray()).joinToString("") { "%02x".format(it) },
    )

    /** A recording that is this much shorter or longer was cut (or restored) since, here or by Windows: the times do not fit any more. */
    private const val SAME_LENGTH_MS = 500

    private const val LENGTH = "length\t"

    fun write(context: Context, text: String, words: List<TimedWord>, lengthMs: Int) {
        if (words.isNotEmpty()) save(context, text, listOf(LENGTH + lengthMs) + words.map { "${it.startMs}\t${it.word}" })
    }

    private fun save(context: Context, text: String, lines: List<String>) {
        runCatching { file(context, text).apply { parentFile?.mkdirs() }.writeText(lines.joinToString("\n")) }
    }

    private fun lines(context: Context, text: String): List<String> =
        runCatching { file(context, text).takeIf { it.isFile }?.readLines() }.getOrNull().orEmpty()

    /** The words with their times for a recording of [lengthMs] (0: not known yet); empty when they are not known for it. */
    fun read(context: Context, text: String, lengthMs: Long): List<TimedWord> {
        val lines = lines(context, text)
        val heard = lines.firstOrNull()?.takeIf { it.startsWith(LENGTH) }?.removePrefix(LENGTH)?.toLongOrNull()   // not noted by older versions
        if (heard != null && lengthMs > 0 && abs(heard - lengthMs) > SAME_LENGTH_MS) return emptyList()
        return lines.mapNotNull { line -> line.substringBefore('\t').toIntOrNull()?.let { TimedWord(it, line.substringAfter('\t')) } }
    }

    /** The transcript was corrected by hand: the times stay with the new text. */
    fun move(context: Context, before: String, after: String) {
        if (before.trim() != after.trim()) lines(context, before).takeIf { it.isNotEmpty() }?.let { save(context, after, it) }
    }
}
