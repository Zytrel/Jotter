package app.jotter.wear

import java.io.ByteArrayOutputStream

/** Header line that precedes the audio bytes on the channel; see docs/wear-protocol.md. */
data class NoteHeader(
    val id: String,
    val startedAt: String,
    val durationMs: Long,
    val ext: String = "m4a",
) {
    fun toJson(size: Long): String =
        """{"v":1,"id":"${escape(id)}","startedAt":"${escape(startedAt)}","durationMs":$durationMs,""" +
            """"ext":"${escape(ext)}","size":$size,"source":"wear"}"""

    /** One UTF-8 JSON line terminated by `\n`; exactly [size] audio bytes follow. */
    fun encode(size: Long): ByteArray {
        val bytes = ByteArrayOutputStream()
        bytes.write((toJson(size) + "\n").toByteArray(Charsets.UTF_8))
        return bytes.toByteArray()
    }

    private fun escape(value: String) = value.replace("\\", "\\\\").replace("\"", "\\\"")
}
