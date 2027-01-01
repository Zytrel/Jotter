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

/**
 * Several [TextUpdate]s in one message, `{"v":1,"items":[…]}`: each item is the payload of a single one as a string
 * (docs/wear-protocol.md). The phone sends this to a watch app that declares it, for example the first listing of "Full sync".
 */
object TextBatch {
    /** The items as they were sent; null for another version or anything odd. */
    fun parse(payload: String): List<String>? = runCatching {
        val o = JSONObject(payload)
        val items = o.getJSONArray("items")
        List(items.length()) { items.getString(it) }.takeIf { o.getInt("v") == 1 }
    }.getOrNull()

    /**
     * Takes each item in turn and gives the answer for the phone: `id sha256` for one that was taken, the id alone for a
     * recording that is not here (unless [silent] says to leave it open). An item that cannot be read gets no line, so the
     * phone sends it again and nothing is lost by one bad item.
     */
    fun answer(items: List<String>, take: (TextUpdate) -> Boolean, silent: (String) -> Boolean): String {
        val lines = mutableListOf<String>()
        for (item in items) {
            val update = TextUpdate.parse(item) ?: continue
            // A storage failure is neither a confirmation nor evidence that the note is gone.
            val taken = try { take(update) } catch (_: java.io.IOException) { continue }
            if (taken) lines += "${update.id} ${sha256(item.toByteArray(Charsets.UTF_8))}"
            else if (!silent(update.id)) lines += update.id
        }
        return lines.joinToString("\n")
    }

    fun sha256(bytes: ByteArray): String = java.security.MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }
}
