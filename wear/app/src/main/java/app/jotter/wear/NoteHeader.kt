package app.jotter.wear

import java.io.ByteArrayOutputStream

/** Header line that precedes the audio bytes on the channel; see docs/wear-protocol.md. */
data class NoteHeader(
    val id: String,
    val startedAt: String,
    val durationMs: Long,
    val ext: String = "m4a",
) {
    /** [keeps]: the watch keeps the recording after the phone confirmed it ("Delete after sync" is off). */
    fun toJson(size: Long, keeps: Boolean): String =
        """{"v":1,"id":"${escape(id)}","startedAt":"${escape(startedAt)}","durationMs":$durationMs,""" +
            """"ext":"${escape(ext)}","size":$size,"source":"wear","keeps":$keeps}"""

    /** One UTF-8 JSON line terminated by `\n`; exactly [size] audio bytes follow. */
    fun encode(size: Long, keeps: Boolean): ByteArray {
        val bytes = ByteArrayOutputStream()
        bytes.write((toJson(size, keeps) + "\n").toByteArray(Charsets.UTF_8))
        return bytes.toByteArray()
    }

    private fun escape(value: String) = value.replace("\\", "\\\\").replace("\"", "\\\"")
}
