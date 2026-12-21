package app.jotter.wear

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONObject
import java.io.File
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import java.time.temporal.ChronoUnit
import java.util.UUID

/** Why queued notes are still waiting; shown in the menu so the watch can say what is wrong. */
enum class SendStatus { IDLE, PHONE_UNREACHABLE, AWAITING_ACK, FAILED }

/** A recorded note that has not been acknowledged by the phone yet. */
data class PendingNote(val header: NoteHeader, val audio: File, val meta: File, val lastSentAt: Long)

/**
 * Notes live in the app's private storage: `<id>.m4a` plus `<id>.json` (header fields and the time of the last
 * send attempt). A note is deleted only when the phone acknowledged it.
 */
class NoteStore private constructor(context: Context) {
    private val appContext = context.applicationContext
    private val dir = File(context.filesDir, "notes").apply { mkdirs() }
    private val _pending = MutableStateFlow(0)
    val pendingCount: StateFlow<Int> = _pending
    private val _sendStatus = MutableStateFlow(SendStatus.IDLE)
    val sendStatus: StateFlow<SendStatus> = _sendStatus

    fun setSendStatus(status: SendStatus) {
        _sendStatus.value = status
    }

    init {
        refresh()
    }

    /** A new, empty file to record into. */
    fun newRecordingFile(id: String): File = File(dir, "$id.m4a.part")

    fun newId(): String = UUID.randomUUID().toString()

    /** Turns a finished recording into a queued note. */
    fun commit(id: String, recording: File, durationMs: Long) {
        val header = NoteHeader(
            id = id,
            startedAt = OffsetDateTime.now().minus(durationMs, ChronoUnit.MILLIS).format(DateTimeFormatter.ISO_OFFSET_DATE_TIME),
            durationMs = durationMs,
        )
        val audio = File(dir, "$id.m4a")
        if (!recording.renameTo(audio)) return
        File(dir, "$id.json").writeText(metaJson(header, 0L))
        refresh()
    }

    /** Removes a recording that was cancelled or failed. */
    fun discard(recording: File) {
        recording.delete()
    }

    fun pending(): List<PendingNote> =
        (dir.listFiles { f -> f.name.endsWith(".json") } ?: emptyArray())
            .mapNotNull { meta ->
                runCatching {
                    val json = JSONObject(meta.readText())
                    val id = json.getString("id")
                    val audio = File(dir, "$id.m4a")
                    if (!audio.exists()) return@runCatching null
                    PendingNote(
                        NoteHeader(id, json.getString("startedAt"), json.getLong("durationMs")),
                        audio,
                        meta,
                        json.optLong("lastSentAt", 0L),
                    )
                }.getOrNull()
            }
            .sortedBy { it.header.startedAt }

    /**
     * Notes the time of a send. The phone may have confirmed the note while it was being sent: then the note has already left
     * the queue, and writing the time would put it back (sent again, or counted as waiting for good).
     */
    fun markSent(note: PendingNote) {
        stampSent(note.meta, metaJson(note.header, System.currentTimeMillis()))
    }

    /** Called when the phone confirmed the note. */
    fun acknowledge(id: String) {
        synchronized(QUEUE) {
            // The sidecar leaves the queue either way; the audio stays only when "Delete after sync" is off.
            if (WatchSettings.get(appContext).deleteAfterSync.value) File(dir, "$id.m4a").delete()
            File(dir, "$id.json").delete()
        }
        refresh()
    }

    fun refresh() {
        _pending.value = dir.listFiles { f -> f.name.endsWith(".json") }?.size ?: 0
    }

    private fun metaJson(header: NoteHeader, lastSentAt: Long) = JSONObject()
        .put("id", header.id)
        .put("startedAt", header.startedAt)
        .put("durationMs", header.durationMs)
        .put("lastSentAt", lastSentAt)
        .toString()

    companion object {
        /** Guards a note's sidecar between the send loop and the phone's confirmation. */
        private val QUEUE = Any()

        /**
         * Replaces the sidecar [meta] with [json] only while it is still there (still queued). Written next to it and renamed
         * over it, so a sidecar is never left half written. Returns whether it was written.
         */
        internal fun stampSent(meta: File, json: String): Boolean = synchronized(QUEUE) {
            if (!meta.exists()) return false
            val next = File(meta.parentFile, meta.name + ".tmp")
            next.writeText(json)
            if (!next.renameTo(meta)) { next.delete(); return false }
            true
        }

        @Volatile
        private var instance: NoteStore? = null

        fun get(context: Context): NoteStore =
            instance ?: synchronized(this) {
                instance ?: NoteStore(context.applicationContext).also { instance = it }
            }
    }
}
