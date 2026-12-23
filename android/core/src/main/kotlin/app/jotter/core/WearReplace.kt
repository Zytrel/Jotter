package app.jotter.core

/** The way back to the watch: an edited recording replaces the copy the watch kept (docs/wear-protocol.md). */
object WearReplace {
    const val PATH = "/jotter/replace/v1"
    const val OFFER_PATH = "/jotter/offer/v1"
    const val WANT_PATH = "/jotter/want/v1"
    const val GONE_PATH = "/jotter/gone/v1"
    const val REPLACED_PATH = "/jotter/replaced/v1"

    /** The JSON line before the audio. [id] was checked when the recording came in ([WearHeader.parse]), so nothing needs escaping. */
    fun header(id: String, size: Long, sha256: String, durationMs: Long): String =
        """{"v":1,"id":"$id","size":$size,"sha256":"$sha256","durationMs":$durationMs}"""

    /** Payload of [REPLACED_PATH], "id sha256"; null when it is something else. */
    fun parseReplaced(payload: String): Pair<String, String>? {
        val parts = payload.trim().split(' ')
        if (parts.size != 2 || !Regex("""[0-9A-Fa-f]{64}""").matches(parts[1])) return null
        return parts[0] to parts[1]
    }
}
