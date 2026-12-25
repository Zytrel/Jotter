package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.time.LocalDateTime
import java.time.OffsetDateTime
import java.time.temporal.ChronoUnit

/**
 * "Full sync" on the watch: a recording the user deleted there is deleted in the phone app too (docs/wear-protocol.md). Nothing
 * is ever concluded from a recording that is merely missing on the watch: only this explicit message deletes, and only the
 * one file that is known to be that recording.
 */
object WatchErase {
    /** What the watch asks to delete: the recording's id and when it was started (the watch's local time). */
    data class Request(val id: String, val started: LocalDateTime)

    /** Null for anything that is not such a request (another version, a bad id or time). */
    fun parse(payload: String): Request? = runCatching {
        val o = Json.parseToJsonElement(payload.trim()).jsonObject
        if (o["v"]?.jsonPrimitive?.int != 1) return null
        val id = o["id"]!!.jsonPrimitive.content
        if (!Regex("""[A-Za-z0-9-]{8,64}""").matches(id)) return null
        Request(id, OffsetDateTime.parse(o["startedAt"]!!.jsonPrimitive.content).toLocalDateTime())
    }.getOrNull()

    /**
     * A request as the phone notes it until it is carried out: when it came and from which watch. One the phone cannot carry
     * out yet ([Step.Wait]) stays noted. The watch says it again while it still stands, and the note is then written anew; one
     * that was not said again for [NOTED_MS] does not stand any more. Without that limit a deletion the watch has given up
     * or forgotten (its app was set up anew) would be carried out weeks later, by the next request for another recording.
     */
    data class Noted(val at: Long, val node: String, val request: Request) {
        fun stands(now: Long) = now - at <= NOTED_MS
    }

    const val NOTED_MS = 24 * 60 * 60 * 1000L

    /** What is kept for a request with this [payload] that came from [node] at [at]. */
    fun note(at: Long, node: String, payload: String) = "$at\n$node\n$payload"

    /** Reads what [note] wrote for the request [id]; null for anything else. */
    fun noted(id: String, value: String): Noted? {
        val parts = value.split('\n', limit = 3)
        if (parts.size != 3) return null
        val at = parts[0].toLongOrNull() ?: return null
        val request = parse(parts[2])?.takeIf { it.id == id } ?: return null
        return Noted(at, parts[1], request)
    }

    enum class Step {
        /** Delete the file [WatchCopy.name], the way a deletion by hand in the app does. */
        Delete,
        /** Nothing is deleted; the watch is answered and the link to its copy, which is gone, is forgotten. */
        Keep,
        /** Cannot be told now (the recording is still in the inbox, the folder is not usable): no answer, the watch asks again. */
        Wait,
    }

    /**
     * [copy]: what the phone knows of the recording (null: nothing, e.g. it was deleted here long ago). [folder]: the audio
     * folder in use, empty when none is usable right now. [files]: the names in it. [starred]: by name without extension.
     *
     * Kept: a starred recording; a recording of another folder or one whose link was never proven (an older entry without a
     * folder); a file whose name carries another time than the recording's start, which says it is not that recording.
     */
    fun step(request: Request, copy: WatchCopy?, folder: String, files: Collection<String>, starred: (String) -> Boolean): Step {
        if (copy == null || copy.isDeleted) return Step.Keep
        if (copy.pending || folder.isEmpty()) return Step.Wait
        if (!copy.inFolder(folder) || copy.name !in files) return Step.Keep
        val base = copy.name.substringBeforeLast('.')
        val named = NoteNaming.recordedAt(base)
        if (named != null && named != request.started.truncatedTo(ChronoUnit.MINUTES)) return Step.Keep
        return if (starred(base)) Step.Keep else Step.Delete
    }
}
