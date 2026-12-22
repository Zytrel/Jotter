package app.jotter.core

import java.math.RoundingMode
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import java.util.Locale

/** How the info dialog writes the properties of a recording. Jotter.Core NoteInfo does the same. */
object NoteInfo {
    /** "M4A (AAC)"; only the container when the codec is unknown or has the same name ("MP3"). */
    fun formatName(extension: String, codec: String?): String {
        val container = extension.removePrefix(".").uppercase(Locale.ROOT)
        return if (codec == null || codec.equals(container, ignoreCase = true)) container else "$container ($codec)"
    }

    /** "512 B", "48 KB" or "1.2 MB" (1 KB = 1024 bytes). */
    fun size(bytes: Long, locale: Locale): String {
        if (bytes < 1024) return "$bytes B"
        val kb = bytes / 1024.0
        return if (kb < 1023.5) number(kb, "0", locale) + " KB" else number(kb / 1024, "0.#", locale) + " MB"
    }

    /** The average over the whole file, for when the stream does not name its bitrate; null without a length. */
    fun averageBitrate(bytes: Long, durationMs: Long): Long? = if (bytes > 0 && durationMs > 0) bytes * 8000 / durationMs else null

    fun bitrate(bitsPerSecond: Long): String = "${(bitsPerSecond + 500) / 1000} kbit/s"

    fun sampleRate(hertz: Int, locale: Locale): String = number(hertz / 1000.0, "0.###", locale) + " kHz"

    fun channels(count: Int): String = when (count) { 1 -> "Mono"; 2 -> "Stereo"; else -> count.toString() }

    private fun number(value: Double, pattern: String, locale: Locale): String =
        DecimalFormat(pattern, DecimalFormatSymbols.getInstance(locale)).apply { roundingMode = RoundingMode.HALF_UP }.format(value)
}
