package app.jotter.wear

import org.json.JSONObject

/** Title and transcript of a kept recording, as the phone has them now (docs/wear-protocol.md). */
data class TextUpdate(val id: String, val title: String, val text: String) {
    companion object {
        /** Null for another version or anything odd. */
        fun parse(payload: String): TextUpdate? = runCatching {
            val o = JSONObject(payload)
            TextUpdate(o.getString("id"), o.getString("title"), o.getString("text"))
                .takeIf { o.getInt("v") == 1 && ID.matches(it.id) }
        }.getOrNull()

        /** The id becomes part of a file name. */
        private val ID = Regex("[A-Za-z0-9-]{1,64}")
    }
}
