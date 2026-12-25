package app.jotter.core

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

/** The way back to the watch: an edited recording replaces the copy the watch kept (docs/wear-protocol.md). */
object WearReplace {
    /** Declared by a watch app that answers what is sent here. Nothing goes to a watch without it, or out of reach. */
    const val WATCH_CAPABILITY = "jotter_watch_copies"

    const val PATH = "/jotter/replace/v1"
    const val OFFER_PATH = "/jotter/offer/v1"
    const val WANT_PATH = "/jotter/want/v1"
    const val GONE_PATH = "/jotter/gone/v1"
    const val REPLACED_PATH = "/jotter/replaced/v1"

    /** The JSON line before the audio. [id] was checked when the recording came in ([WearHeader.parse]), so nothing needs escaping. */
    fun header(id: String, size: Long, sha256: String, durationMs: Long): String =
        """{"v":1,"id":"$id","size":$size,"sha256":"$sha256","durationMs":$durationMs}"""

    // Title and transcript of a kept recording: small enough for a message, sent whether or not audio goes back.
    const val TEXT_PATH = "/jotter/text/v1"
    const val TEXTED_PATH = "/jotter/texted/v1"

    /** A message holds about 100 KB; a transcript longer than this many characters is cut. */
    private const val MAX_TEXT = 30_000

    /**
     * [startedAt] and [durationMs] only for a watch with "Full sync" ([MIRROR_PATH]): with them it can list a recording it
     * does not have. Another watch ignores them. [starred]: the recording is protected from deletion; the watch shows the star
     * and offers no deletion for it.
     */
    fun textPayload(id: String, title: String, text: String, startedAt: String = "", durationMs: Long = 0, starred: Boolean = false): String {
        val cut = if (text.length <= MAX_TEXT) text else text.take(MAX_TEXT).trimEnd { it.isHighSurrogate() } + "…"
        val fields = mutableMapOf("v" to JsonPrimitive(1), "id" to JsonPrimitive(id), "title" to JsonPrimitive(title), "text" to JsonPrimitive(cut))
        if (startedAt.isNotEmpty()) {
            fields["startedAt"] = JsonPrimitive(startedAt)
            fields["durationMs"] = JsonPrimitive(durationMs)
        }
        // Only said when set, so that nothing is sent anew for recordings without a star.
        if (starred) fields["star"] = JsonPrimitive(true)
        return JsonObject(fields).toString()
    }

    /**
     * Declared by a watch app that takes several [TEXT_PATH] payloads in one message ([TEXTS_PATH]). A watch without it gets
     * them one by one, as before.
     */
    const val BATCH_CAPABILITY = "jotter_watch_text_batch"

    /**
     * Phone to watch, `{"v":1,"items":[…]}`: each item is one [textPayload] as a string, exactly as it would go out alone.
     * The first listing of a "Full sync" would otherwise be one message and one answer per recording.
     */
    const val TEXTS_PATH = "/jotter/texts/v1"

    /**
     * Watch to phone, one line per item it could read: `id sha256` (of the item's bytes) for one it took, the `id` alone for
     * a recording it does not have (what [GONE_PATH] says for a single one). An item without a line is sent again.
     */
    const val TEXTS_DONE_PATH = "/jotter/textsdone/v1"

    /** A message holds about 100 KB: a batch stays well under it, and so does its answer (about 100 bytes per item). */
    const val BATCH_BYTES = 60_000
    const val BATCH_ITEMS = 300

    fun textsPayload(items: List<String>): String =
        JsonObject(mapOf("v" to JsonPrimitive(1), "items" to JsonArray(items.map(::JsonPrimitive)))).toString()

    /**
     * [payloads] in their order, split into messages: a group of one goes out alone over [TEXT_PATH], a larger one over
     * [TEXTS_PATH]. A payload that is too large for a batch stands alone, as it always went.
     */
    fun textBatches(payloads: List<String>, maxBytes: Int = BATCH_BYTES, maxItems: Int = BATCH_ITEMS): List<List<String>> {
        val groups = mutableListOf<List<String>>()
        var group = mutableListOf<String>()
        var bytes = 0
        for (payload in payloads) {
            // As it stands in the batch: quoted and escaped, with its comma.
            val cost = JsonPrimitive(payload).toString().toByteArray(Charsets.UTF_8).size + 1
            if (group.isNotEmpty() && (bytes + cost > maxBytes || group.size >= maxItems)) {
                groups += group
                group = mutableListOf()
                bytes = 0
            }
            group += payload
            bytes += cost
        }
        if (group.isNotEmpty()) groups += group
        return groups
    }

    /** The lines of [TEXTS_DONE_PATH]: id and the hash, null for a recording the watch does not have. Odd lines are left out. */
    fun parseTextsDone(payload: String): List<Pair<String, String?>> = payload.lineSequence().mapNotNull { line ->
        val parts = line.trim().split(' ')
        when {
            parts[0].isEmpty() -> null
            parts.size == 1 -> parts[0] to null
            parts.size == 2 && HASH.matches(parts[1]) -> parts[0] to parts[1]
            else -> null
        }
    }.toList()

    private val HASH = Regex("""[0-9A-Fa-f]{64}""")

    /**
     * Watch to phone, "1" or "0": "Full sync" is on or off on that watch. On: the watch lists every recording of the audio
     * folder, so the phone sends title and transcript of all of them, and the audio of one when the watch asks ([FETCH_PATH]).
     * The phone answers [MIRRORED_PATH] with the same payload.
     */
    const val MIRROR_PATH = "/jotter/mirror/v1"
    const val MIRRORED_PATH = "/jotter/mirrored/v1"

    /** Watch to phone, payload the id: the recording is to be played, send its audio now (over [PATH]). */
    const val FETCH_PATH = "/jotter/fetch/v1"

    /** Watch to phone, payload the id, in answer to [OFFER_PATH]: the watch lists the recording but keeps no audio of it. */
    const val DROPPED_PATH = "/jotter/dropped/v1"

    /**
     * Watch to phone, empty: the watch app was opened and asks for a look at what changed. That covers what the phone could
     * not deliver when it changed, because the watch was out of reach.
     */
    const val CHECK_PATH = "/jotter/check/v1"

    /**
     * Phone to watch, payload the id: this recording was deleted on the phone or another device, so the copy the watch kept goes
     * too. The watch answers [GONE_PATH] once it does not have it (any more); a recording it has not handed over yet stays.
     */
    const val DELETE_PATH = "/jotter/delete/v1"

    /**
     * Watch to phone, `{"v":1,"id":…,"startedAt":…}`: the user deleted this recording on the watch with "Full sync" on, so the
     * phone app deletes it too ([WatchErase]). Said again until the phone answers [ERASED_PATH].
     */
    const val ERASE_PATH = "/jotter/erase/v1"

    /** Phone to watch, payload the id: the phone took note; it deleted the recording or keeps it for a reason of its own. */
    const val ERASED_PATH = "/jotter/erased/v1"

    /** Payload of [REPLACED_PATH] and [TEXTED_PATH], "id sha256"; null when it is something else. */
    fun parseReplaced(payload: String): Pair<String, String>? {
        val parts = payload.trim().split(' ')
        if (parts.size != 2 || !HASH.matches(parts[1])) return null
        return parts[0] to parts[1]
    }
}
