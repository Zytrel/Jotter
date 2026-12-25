package app.jotter.wear

import org.json.JSONObject

/** Title and transcript of a kept recording, as the phone has them now (docs/wear-protocol.md). */
data class TextUpdate(
    val id: String, val title: String, val text: String,
    /** Only for a watch with "Full sync": when the recording was made and how long it is, to list one that is not here. */
    val startedAt: String? = null, val durationMs: Long = 0L,
    /** Starred in the phone app: protected from deletion, here too. */
    val starred: Boolean = false,
) {
    companion object {
        /** Null for another version or anything odd. */
        fun parse(payload: String): TextUpdate? = runCatching {
            val o = JSONObject(payload)
            val started = o.optString("startedAt").takeIf { it.isNotEmpty() && runCatching { java.time.OffsetDateTime.parse(it) }.isSuccess }
            TextUpdate(o.getString("id"), o.getString("title"), o.getString("text"), started, o.optLong("durationMs").coerceAtLeast(0L), o.optBoolean("star"))
                .takeIf { o.getInt("v") == 1 && ID.matches(it.id) }
        }.getOrNull()

        /** The id becomes part of a file name. */
        private val ID = Regex("[A-Za-z0-9-]{1,64}")
    }
}
