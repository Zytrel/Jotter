package app.jotter.wear

import org.json.JSONObject
import java.io.File
import java.io.InputStream
import java.security.MessageDigest

/** The header line of an edited recording coming back from the phone (docs/wear-protocol.md). */
data class Replacement(val id: String, val size: Long, val sha256: String, val durationMs: Long) {

    /** Writes the audio that follows the header into [target]; false when it is cut short or not what the header says. */
    fun receive(input: InputStream, target: File): Boolean = receiveFile(input, target, size, sha256)

    companion object {
        private const val MAX_SIZE = 200L * 1024 * 1024

        /** Reads and checks the header line; null for another version or anything odd. */
        fun read(input: InputStream): Replacement? {
            val line = readHeaderLine(input) ?: return null
            return runCatching {
                val o = JSONObject(line)
                val r = Replacement(o.getString("id"), o.getLong("size"), o.getString("sha256"), o.getLong("durationMs"))
                r.takeIf { o.getInt("v") == 1 && ID.matches(r.id) && r.size in 1..MAX_SIZE }
            }.getOrNull()
        }

        /** The id becomes part of a file name. */
        private val ID = Regex("[A-Za-z0-9-]{1,64}")
    }
}

private const val MAX_HEADER = 4096

/** The JSON line a channel from the phone begins with; null when it is cut short or too long. */
internal fun readHeaderLine(input: InputStream): String? {
    val line = java.io.ByteArrayOutputStream()
    while (true) {
        val b = input.read()
        if (b < 0 || line.size() > MAX_HEADER) return null
        if (b == '\n'.code) return line.toString("UTF-8")
        line.write(b)
    }
}

/** Writes the next [size] bytes into [target]; false when there are fewer or their SHA-256 is another. */
internal fun receiveFile(input: InputStream, target: File, size: Long, sha256: String): Boolean {
    val digest = MessageDigest.getInstance("SHA-256")
    target.outputStream().use { out ->
        val buffer = ByteArray(16 * 1024)
        var left = size
        while (left > 0) {
            val n = input.read(buffer, 0, minOf(buffer.size.toLong(), left).toInt())
            if (n < 0) return false
            out.write(buffer, 0, n)
            digest.update(buffer, 0, n)
            left -= n
        }
        out.fd.sync()
    }
    return digest.digest().joinToString("") { "%02x".format(it) }.equals(sha256, ignoreCase = true)
}
