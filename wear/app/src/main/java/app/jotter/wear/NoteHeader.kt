package app.jotter.wear

import java.io.ByteArrayOutputStream
import java.io.DataOutputStream

/** Header that precedes the audio bytes on the channel; see docs/wear-protocol.md. */
data class NoteHeader(
    val id: String,
    val recordedAt: String,
    val durationMs: Long,
    val mimeType: String = "audio/mp4",
    val extension: String = "m4a",
) {
    fun toJson(): String =
        """{"version":1,"id":"${escape(id)}","recordedAt":"${escape(recordedAt)}","durationMs":$durationMs,""" +
            """"mimeType":"${escape(mimeType)}","extension":"${escape(extension)}"}"""

    /** 4-byte big-endian length followed by the UTF-8 JSON. */
    fun encode(): ByteArray {
        val json = toJson().toByteArray(Charsets.UTF_8)
        val bytes = ByteArrayOutputStream()
        DataOutputStream(bytes).apply {
            writeInt(json.size)
            write(json)
        }
        return bytes.toByteArray()
    }

    private fun escape(value: String) = value.replace("\\", "\\\\").replace("\"", "\\\"")
}
