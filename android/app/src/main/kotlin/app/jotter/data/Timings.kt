package app.jotter.data

import android.content.Context
import app.jotter.core.TimedWord
import java.io.File
import java.security.MessageDigest

/**
 * When the words of a transcript made on this phone were heard. Kept in the app's own storage under the text itself, so it
 * survives renaming; a transcript from elsewhere has none.
 */
object Timings {
    private fun file(context: Context, text: String) = File(
        context.filesDir,
        "timings/" + MessageDigest.getInstance("MD5").digest(text.trim().toByteArray()).joinToString("") { "%02x".format(it) },
    )

    fun write(context: Context, text: String, words: List<TimedWord>) {
        if (words.isEmpty()) return
        runCatching {
            file(context, text).apply { parentFile?.mkdirs() }.writeText(words.joinToString("\n") { "${it.startMs}\t${it.word}" })
        }
    }

    fun read(context: Context, text: String): List<TimedWord> = runCatching {
        file(context, text).takeIf { it.isFile }?.readLines()?.mapNotNull { line ->
            val at = line.substringBefore('\t').toIntOrNull()
            at?.let { TimedWord(it, line.substringAfter('\t')) }
        }
    }.getOrNull().orEmpty()

    /** The transcript was corrected by hand: the times stay with the new text. */
    fun move(context: Context, before: String, after: String) {
        if (before.trim() != after.trim()) write(context, after, read(context, before))
    }
}
