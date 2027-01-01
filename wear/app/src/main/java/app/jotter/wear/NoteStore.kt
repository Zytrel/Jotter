package app.jotter.wear

import android.content.Context
import android.media.MediaMetadataRetriever
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.temporal.ChronoUnit
import java.util.UUID
import java.util.concurrent.TimeUnit

/** A recorded note that has not been acknowledged by the phone yet. */
data class PendingNote(val header: NoteHeader, val audio: File, val meta: File, val lastSentAt: Long) {
    /** A clock correction must not leave the recording waiting for a future send time. */
    fun waitingForAck(now: Long) = lastSentAt > 0 && now - lastSentAt in 0 until TimeUnit.MINUTES.toMillis(2)
}

/**
 * A recording that is on the watch. [sent] means the phone confirmed it, so the watch only holds a copy. [title] comes from
 * the phone and is empty until it sends one. The transcript is read when it is shown ([NoteStore.transcript]);
 * [transcriptAt] is when the one that is there arrived, 0 without one. Without [hasAudio] ("Full sync") the watch knows the
 * recording, its title and transcript, and fetches the audio from the phone when it is played.
 */
data class WatchNote(
    val id: String, val startedAt: OffsetDateTime, val durationMs: Long, val sent: Boolean, val audio: File,
    val title: String = "", val transcriptAt: Long = 0L, val hasAudio: Boolean = true,
    /** Starred in the phone app: it cannot be deleted, here neither. */
    val starred: Boolean = false,
) {
    val hasTranscript get() = transcriptAt != 0L
}

/** A recording deleted here by hand with "Full sync" on, which the phone still has to be told ([NoteStore.erasures]). */
data class Erasure(val id: String, val startedAt: String)

/** What the watch answers when the phone offers an edited version of a recording. */
enum class Offer { WANT, GONE, LATER, DROPPED }

/**
 * Notes live in the app's private storage: `<id>.m4a` plus a sidecar. `<id>.json` (header fields and the time of the last send
 * attempt) means queued; `<id>.sent` (the same and the time of the confirmation) means the phone has it and the watch keeps a
 * copy because "Delete after sync" is off. If both exist, the note counts as queued. A queued note is deleted only when the
 * phone acknowledged it or the user deletes it. With "Full sync" a `<id>.sent` without audio is a recording of the phone app
 * whose audio is fetched when it is played. `<id>.gone` is left by a recording the user deleted with "Full sync" on, until
 * the phone answered that it knows.
 */
class NoteStore internal constructor(
    private val dir: File,
    private val deleteAfterSync: () -> Boolean,
    private val keepDays: () -> Int,
    private val lengthOf: (File) -> Long,
    private val clock: () -> Long = System::currentTimeMillis,
    private val fullSync: () -> Boolean = { false },
) {
    private val _pending = MutableStateFlow(0)
    private val _notes = MutableStateFlow(emptyList<WatchNote>())
    private val _sending = MutableStateFlow<String?>(null)
    val pendingCount: StateFlow<Int> = _pending

    /** Everything on the watch, newest first. */
    val notes: StateFlow<List<WatchNote>> = _notes

    /** The id of the note that is going out right now. */
    val sending: StateFlow<String?> = _sending
    val sendTracker = SendTracker()

    private val _receiving = MutableStateFlow<String?>(null)

    /** The id of the recording whose audio is coming in from the phone right now. */
    val receiving: StateFlow<String?> = _receiving

    /** The note that is open in the player; it is not cleared away under the user. */
    private var held: String? = null

    /**
     * What the list shows of a note's text file, read once: the list is rebuilt after every change, and with many kept
     * recordings that meant reading every transcript again each time. Null: the note has no text. Guarded by [QUEUE].
     */
    private val texts = HashMap<String, ListedText?>()

    private class ListedText(val title: String, val transcriptAt: Long, val starred: Boolean)

    /**
     * What the `.sent` sidecars say, read once like [texts]: the list is rebuilt and the kept recordings are gone through
     * after every change, also on the main thread when the player closes, and with "Full sync" that meant reading hundreds of
     * small files each time. Every such file is written by [keep] and removed by [remove], which keep this in step. One that
     * cannot be read is not noted, it is tried again. Guarded by [QUEUE].
     */
    private val sents = HashMap<String, SentMeta>()

    /** [header] and [startedAt] are null when the sidecar does not say them: such a recording is not listed. */
    private class SentMeta(val header: NoteHeader?, val startedAt: OffsetDateTime?, val since: Long, val drop: Boolean)

    init {
        dir.mkdirs()
    }

    private fun audio(id: String) = File(dir, "$id.m4a")
    private fun queued(id: String) = File(dir, "$id.json")
    private fun kept(id: String) = File(dir, "$id.sent")
    private fun textFile(id: String) = File(dir, "$id.text")
    private fun erasure(id: String) = File(dir, "$id.gone")

    /** A new, empty file to record into. */
    fun newRecordingFile(id: String): File = File(dir, id + RECORDING)

    fun newId(): String = UUID.randomUUID().toString()

    /** Turns a finished recording into a queued note. */
    fun commit(id: String, recording: File, durationMs: Long, endedAt: Instant = Instant.now()): Boolean {
        val header = NoteHeader(
            id = id,
            startedAt = endedAt.atZone(ZoneId.systemDefault()).toOffsetDateTime().minus(durationMs, ChronoUnit.MILLIS).format(DateTimeFormatter.ISO_OFFSET_DATE_TIME),
            durationMs = durationMs,
        )
        synchronized(QUEUE) {
            // renameTo can replace an existing target. Neither half of an older note may be overwritten.
            if (audio(id).exists() || queued(id).exists() || kept(id).exists() || erasure(id).exists()) return false
            // The sidecar first: audio without one would be taken for a note that was sent long ago.
            write(queued(id), metaJson(header, 0L))
            if (!recording.renameTo(audio(id))) {
                queued(id).delete()
                return false
            }
        }
        refresh()
        return true
    }

    /** Removes a recording that was cancelled or failed. */
    fun discard(recording: File) {
        recording.delete()
    }

    fun pending(): List<PendingNote> = files(".json")
        .mapNotNull { meta ->
            runCatching {
                val json = JSONObject(meta.readText())
                val id = json.getString("id")
                if (!audio(id).exists()) return@runCatching null
                PendingNote(header(json), audio(id), meta, json.optLong("lastSentAt", 0L))
            }.getOrNull()
        }
        .sortedBy { it.header.startedAt }

    /**
     * Marks the note as going out, so that it cannot be deleted meanwhile. False when it is no longer queued: the user deleted
     * it or the phone confirmed it since the pass began.
     */
    fun beginSend(note: PendingNote): Boolean = synchronized(QUEUE) {
        if (!note.meta.exists() || !note.audio.exists()) return false
        _sending.value = note.header.id
        true
    }

    fun endSend() {
        _sending.value = null
    }

    /**
     * Notes the time of a send. The phone may have confirmed the note while it was being sent: then the note has already left
     * the queue, and writing the time would put it back (sent again, or counted as waiting for good).
     */
    fun markSent(note: PendingNote) {
        stampSent(note.meta, metaJson(note.header, clock()).toString())
    }

    /** A confirmed note stays on the watch. The phone is told with the recording, so that it sends nothing back for one that is gone. */
    val keepsSent: Boolean get() = !deleteAfterSync()

    /** Called when the phone confirmed the note. */
    fun acknowledge(id: String) {
        synchronized(QUEUE) {
            val meta = queued(id)
            // A second confirmation, or one for a note the user has deleted, changes nothing.
            if (meta.exists()) {
                val delete = deleteAfterSync()
                if (delete && held != id) {
                    audio(id).delete()
                    dropText(id)   // the phone may have sent it before this confirmation got through
                }
                // An open note stays until the player is closed, then it goes ("drop").
                if (audio(id).exists()) {
                    // Keep the queue entry until its replacement is durable. A later ack can retry.
                    runCatching { keep(JSONObject(meta.readText()).put("sentAt", clock()).put("drop", delete)) }
                        .getOrElse { return }
                }
                meta.delete()
            }
        }
        refresh()
        sendTracker.acknowledged(_pending.value)
    }

    /**
     * "Full sync": the watch lists every recording of the phone app, and what the user deletes here goes in the phone app
     * too. Not with "Delete after sync", which leaves nothing of a sent recording here.
     */
    val mirrors: Boolean get() = !deleteAfterSync() && fullSync()

    /**
     * Deletes a recording from the watch for good. False when it is just being sent or starred. With [mirrors] the phone is to delete it
     * too ([erasures]). Only this, the user's own deletion, is ever passed on: not a recording cleared away after its time, and
     * not one the phone asked to delete.
     */
    fun delete(id: String): Boolean {
        synchronized(QUEUE) {
            if (_sending.value == id) return false
            // A starred recording is protected: the list offers no deletion for it, and none gets through here.
            if (!queued(id).exists() && listedText(id)?.starred == true) return false
            if (mirrors && runCatching { noteErasure(id) }.isFailure) return false
            // The audio first: should this be cut short, a sidecar alone is harmless.
            remove(id)
        }
        refresh()
        if (_pending.value == 0) sendTracker.idle()
        return true
    }

    /** Written before the recording goes, so that a deletion cut short is told rather than lost. Call under [QUEUE]. */
    private fun noteErasure(id: String) {
        val meta = listOf(queued(id), kept(id)).firstOrNull { it.exists() } ?: return
        val started = runCatching { JSONObject(meta.readText()).getString("startedAt") }.getOrNull() ?: return
        write(erasure(id), JSONObject().put("id", id).put("startedAt", started).put("at", clock()))
    }

    /** The deletions the phone has not answered yet. */
    fun erasures(): List<Erasure> = files(".gone").mapNotNull { file ->
        runCatching { JSONObject(file.readText()).let { Erasure(it.getString("id"), it.getString("startedAt")) } }.getOrNull()
    }

    /** The phone answered the deletion of [id] (it deleted the recording, or keeps it for a reason of its own). */
    fun erased(id: String) {
        erasure(id).delete()
    }

    /**
     * The phone has not answered the deletion of [id] yet. Until then the watch does not tell it that the recording is gone
     * here: the phone would forget which of its files the recording is, and the deletion that follows would find nothing.
     */
    fun awaitsErase(id: String): Boolean = erasure(id).exists()

    /**
     * "Full sync" was switched off and the user wants the recordings off the watch too: every sent recording goes, here only.
     * The phone is not told, and nothing that still waits to be sent is touched.
     */
    fun removeSent() {
        synchronized(QUEUE) {
            val names = names()
            ids(names, ".sent").filter { it != held && "$it.json" !in names }.forEach { remove(it) }
        }
        refresh()
    }

    /** Whether an edited version of [id] can replace what is here now. */
    fun answerOffer(id: String): Offer = synchronized(QUEUE) {
        when {
            queued(id).exists() || erasure(id).exists() -> Offer.LATER
            kept(id).exists() && audio(id).exists() -> if (held == id) Offer.LATER else Offer.WANT
            // Known here, but without its audio: the phone need not offer it, the watch asks when it is played.
            kept(id).exists() && mirrors -> Offer.DROPPED
            else -> Offer.GONE
        }
    }

    /**
     * Puts the edited audio that [input] holds in place of the kept copy of a sent note. The new file is written beside it and
     * renamed over it only when it is complete and nothing happened to the note meanwhile: a deleted note does not come back,
     * and a transfer that breaks off leaves the old recording.
     */
    fun replace(header: Replacement, input: java.io.InputStream): Boolean {
        val id = header.id
        if (!synchronized(QUEUE) { takesAudio(id) }) return false
        val next = File(dir, "$id.replace")
        try {
            _receiving.value = id
            if (!header.receive(input, next)) return false
            synchronized(QUEUE) {
                if (!takesAudio(id)) return false
                val json = JSONObject(kept(id).readText())
                if (!next.renameTo(audio(id))) return false
                // A length the phone could not read (0) does not replace the known one. The time counts for "Delete on watch".
                if (header.durationMs > 0L) json.put("durationMs", header.durationMs)
                keep(json.put("audioAt", clock()))
            }
        } finally {
            _receiving.value = null
            next.delete()
        }
        refresh()
        return true
    }

    /**
     * Whether audio from the phone can be put in place for [id]: over the kept copy unless it is open in the player, or, with
     * "Full sync", for a recording that has no audio here (the player waits for exactly that). Call under [QUEUE].
     */
    private fun takesAudio(id: String): Boolean {
        if (queued(id).exists() || erasure(id).exists() || !kept(id).exists()) return false
        return if (audio(id).exists()) held != id else mirrors
    }

    /**
     * The recording [id] was deleted on the phone: the copy kept here goes too. True when it is not here (any more). One that
     * still waits to be handed over never goes this way (false), and one that is open in the player goes when the player closes.
     */
    fun deletedOnPhone(id: String): Boolean {
        synchronized(QUEUE) {
            if (queued(id).exists()) return false
            erasure(id).delete()   // it is gone there already
            if (held == id) runCatching { keep(JSONObject(kept(id).readText()).put("drop", true)) }
            else remove(id)
        }
        refresh()
        return true
    }

    /**
     * Takes the title and transcript the phone sent; false when the recording is not on the watch (any more). With "Full sync"
     * a recording that is not here is entered without audio, when the phone says when it was made. [soon]: the list follows
     * a moment later, once for all that come in a row.
     */
    fun setText(update: TextUpdate, soon: Boolean = false): Boolean {
        synchronized(QUEUE) {
            val id = update.id
            val here = queued(id).exists() || (kept(id).exists() && (audio(id).exists() || mirrors))
            if (!here) {
                // Not one the user deleted here a moment ago, which the phone has not heard of yet.
                if (!mirrors || update.startedAt == null || erasure(id).exists() || audio(id).exists()) return false
                keep(metaJson(NoteHeader(id, update.startedAt, update.durationMs), 0L).put("sentAt", clock()))
            } else if (update.startedAt != null && !queued(id).exists() && !audio(id).exists()) {
                // Without audio the phone is the only one that knows time and length.
                val json = runCatching { JSONObject(kept(id).readText()) }.getOrNull()
                if (json != null && (json.optString("startedAt") != update.startedAt || json.optLong("durationMs") != update.durationMs))
                    keep(json.put("startedAt", update.startedAt).put("durationMs", update.durationMs))
            }
            write(textFile(id), JSONObject().put("title", update.title).put("text", update.text).put("star", update.starred))
            texts.remove(id)
        }
        if (soon) refreshSoon() else refresh()
        return true
    }

    @Volatile
    private var refreshDue = false

    /** One [refresh] for everything that changes within a moment: a first "Full sync" brings hundreds of titles in a row. */
    private fun refreshSoon() {
        if (refreshDue) return
        refreshDue = true
        REFRESHER.schedule(Runnable { refreshDue = false; refresh() }, 300, TimeUnit.MILLISECONDS)
    }

    /** The transcript the phone sent for [id], empty when there is none. Reads that one file (100 KB at most). */
    fun transcript(id: String): String =
        runCatching { JSONObject(textFile(id).readText()).optString("text") }.getOrDefault("")

    /** Protects [id] from being cleared away while it is open. Opening it also restarts the time "Delete on watch" counts. */
    fun hold(id: String) = synchronized(QUEUE) {
        held = id
        if (!queued(id).exists() && audio(id).exists()) runCatching { keep(JSONObject(kept(id).readText()).put("audioAt", clock())) }
        Unit
    }

    fun release(id: String) {
        synchronized(QUEUE) { if (held == id) held = null }
        clearSent()
    }

    /** Housekeeping, off the main thread: takes in copies kept by earlier versions and clears sent notes that are due. */
    fun tidy() {
        // What a transfer left behind that was cut off with the app.
        files(".replace").filter { clock() - it.lastModified() > TimeUnit.HOURS.toMillis(1) }.forEach { it.delete() }
        // A deletion no phone answered for a long time (an older phone app does not) is given up.
        files(".gone").filter { file ->
            val at = runCatching { JSONObject(file.readText()).getLong("at") }.getOrDefault(0L)
            clock() - at > TimeUnit.DAYS.toMillis(ERASURE_KEPT_DAYS)
        }.forEach { it.delete() }
        // A text whose recording is gone.
        synchronized(QUEUE) {
            val names = names()
            ids(names, ".text").filter { "$it.json" !in names && "$it.sent" !in names }.forEach { dropText(it) }
        }
        recover()
        adopt()
        clearSent()
    }

    /**
     * A finished recording that could not be queued (no space left for its sidecar) is still there under its recording name:
     * it is queued now. One that is being recorded, or was cut off with the app, has no length yet and is left alone. The
     * recorder itself queues one that ended a moment ago.
     */
    private fun recover() {
        for (file in files(RECORDING)) {
            val ended = file.lastModified()
            if (clock() - ended in 0 until TimeUnit.MINUTES.toMillis(1)) continue
            val length = lengthOf(file)
            if (length > 0L) runCatching { commit(file.name.removeSuffix(RECORDING), file, length, Instant.ofEpochMilli(ended)) }
        }
    }

    /** Earlier versions kept the audio of a sent note without its sidecar. Its time limit starts now. */
    private fun adopt() {
        val orphans = synchronized(QUEUE) {
            val names = names()
            ids(names, ".m4a").filter { "$it.json" !in names && "$it.sent" !in names }.map(::audio)
        }
        for (file in orphans) {
            val id = id(file)
            val length = lengthOf(file)   // reads the file, so not under the lock
            synchronized(QUEUE) {
                if (file.isFile && !queued(id).exists() && !kept(id).exists()) {
                    val started = Instant.ofEpochMilli(file.lastModified() - length).atZone(ZoneId.systemDefault()).toOffsetDateTime()
                    val header = NoteHeader(id, started.format(DateTimeFormatter.ISO_OFFSET_DATE_TIME), length)
                    runCatching { keep(metaJson(header, 0L).put("sentAt", clock())) }
                }
            }
        }
    }

    /**
     * Removes sent notes whose time is up. Queued notes are never touched: they exist nowhere else. With "Full sync" only the
     * audio goes when its time is up, the recording stays in the list and the audio comes back from the phone when it is
     * played. That is housekeeping, not a deletion: the phone is never told.
     */
    private fun clearSent() {
        synchronized(QUEUE) {
            // With "Delete after sync" on, the time limit is not shown and does not apply.
            val days = if (deleteAfterSync()) 0 else keepDays()
            val mirror = mirrors
            val names = names()
            for (id in ids(names, ".sent")) {
                if (id == held || "$id.json" in names) continue
                val meta = sentMeta(id) ?: continue
                when {
                    meta.drop -> remove(id)
                    "$id.m4a" !in names -> if (!mirror) remove(id)
                    isDue(meta.since, days, clock()) -> if (mirror) audio(id).delete() else remove(id)
                }
            }
        }
        refresh()
    }

    fun refresh() = synchronized(QUEUE) {
        val waiting = pending().map { watchNote(it.header, sent = false) }
        val mirror = mirrors
        val names = names()
        val sent = ids(names, ".sent").mapNotNull { id ->
            val hasAudio = "$id.m4a" in names
            if ("$id.json" in names || !(mirror || hasAudio)) return@mapNotNull null
            val meta = sentMeta(id) ?: return@mapNotNull null
            watchNote(meta.header ?: return@mapNotNull null, sent = true, meta.startedAt ?: return@mapNotNull null, hasAudio)
        }
        _pending.value = waiting.size
        _notes.value = (waiting + sent).sortedByDescending { it.startedAt.toInstant() }
    }

    private fun files(ending: String): List<File> = dir.listFiles { f -> f.name.endsWith(ending) }?.toList() ?: emptyList()

    private fun id(file: File) = file.name.substringBeforeLast('.')

    /** The names of all files, read once for a pass over many notes instead of asking for each file. */
    private fun names(): Set<String> = dir.list()?.toCollection(LinkedHashSet()) ?: emptySet()

    private fun ids(names: Set<String>, ending: String) = names.filter { it.endsWith(ending) }.map { it.substringBeforeLast('.') }

    private fun remove(id: String) {
        audio(id).delete()
        queued(id).delete()
        kept(id).delete()
        sents.remove(id)
        dropText(id)
    }

    /** What the `.sent` sidecar of [id] says, from [sents] or read now; null when it cannot be read. Call under [QUEUE]. */
    private fun sentMeta(id: String): SentMeta? =
        sents[id] ?: runCatching { sentMeta(JSONObject(kept(id).readText())) }.getOrNull()?.also { sents[id] = it }

    private fun sentMeta(json: JSONObject): SentMeta {
        val header = runCatching { header(json) }.getOrNull()
        val startedAt = header?.let { runCatching { OffsetDateTime.parse(it.startedAt) }.getOrNull() }
        // The time counts from the phone's confirmation, or from when the audio was last fetched or opened.
        return SentMeta(header, startedAt, maxOf(json.optLong("sentAt"), json.optLong("audioAt")), json.optBoolean("drop"))
    }

    private fun dropText(id: String) {
        textFile(id).delete()
        texts.remove(id)
    }

    /** Title and transcript time of [id] for the list, from [texts] or read now. Call under [QUEUE]. */
    private fun listedText(id: String): ListedText? {
        if (texts.containsKey(id)) return texts[id]
        val file = textFile(id)
        val text = if (!file.exists()) null else runCatching { JSONObject(file.readText()) }.getOrNull()?.let {
            ListedText(it.optString("title"), if (it.optString("text").isEmpty()) 0L else file.lastModified().coerceAtLeast(1L), it.optBoolean("star"))
        }
        texts[id] = text
        return text
    }

    /** Writes the `.sent` sidecar of a recording. Call under [QUEUE]. */
    private fun keep(json: JSONObject) {
        val id = json.getString("id")
        // Forgotten first: whatever happens to the file, it is read again rather than believed.
        sents.remove(id)
        write(kept(id), json)
        sents[id] = sentMeta(json)
    }

    /** Report a refused rename just like a failed write. The phone must only get an ack after both succeed. */
    private fun write(target: File, json: JSONObject) {
        val next = File(dir, target.name + ".tmp")
        try {
            next.writeText(json.toString())
            if (!next.renameTo(target)) throw IOException("Cannot replace ${target.name}")
        } catch (e: IOException) {
            if (next.isFile) next.delete()
            throw e
        }
    }

    private fun watchNote(
        header: NoteHeader, sent: Boolean,
        startedAt: OffsetDateTime = OffsetDateTime.parse(header.startedAt), hasAudio: Boolean = audio(header.id).exists(),
    ): WatchNote {
        val text = listedText(header.id)
        return WatchNote(
            header.id, startedAt, header.durationMs, sent, audio(header.id),
            text?.title.orEmpty(), text?.transcriptAt ?: 0L, hasAudio, sent && text?.starred == true,
        )
    }

    private fun header(json: JSONObject) =
        NoteHeader(json.getString("id"), json.getString("startedAt"), json.getLong("durationMs"))

    private fun metaJson(header: NoteHeader, lastSentAt: Long) = JSONObject()
        .put("id", header.id)
        .put("startedAt", header.startedAt)
        .put("durationMs", header.durationMs)
        .put("lastSentAt", lastSentAt)

    companion object {
        /** Guards a note's files between the send loop, the phone's confirmation and the user. */
        private val QUEUE = Any()

        private const val ERASURE_KEPT_DAYS = 30L

        /** The ending of a recording that is not queued yet. */
        private const val RECORDING = ".m4a.part"

        private val REFRESHER by lazy {
            java.util.concurrent.Executors.newSingleThreadScheduledExecutor { run -> Thread(run, "notes-refresh").apply { isDaemon = true } }
        }

        /** Whether a note confirmed at [sentAt] has been kept for [days] days; 0 days means "never". */
        internal fun isDue(sentAt: Long, days: Int, now: Long): Boolean =
            days > 0 && sentAt > 0L && now - sentAt >= TimeUnit.DAYS.toMillis(days.toLong())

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

        private fun audioLength(file: File): Long = runCatching {
            val reader = MediaMetadataRetriever()
            try {
                reader.setDataSource(file.absolutePath)
                reader.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLong()
            } finally {
                reader.release()
            }
        }.getOrNull() ?: 0L

        @Volatile
        private var instance: NoteStore? = null

        /** The list starts empty; [refresh] or [tidy] fills it. */
        fun get(context: Context): NoteStore =
            instance ?: synchronized(this) {
                instance ?: WatchSettings.get(context).let { settings ->
                    NoteStore(
                        dir = File(context.applicationContext.filesDir, "notes"),
                        deleteAfterSync = { settings.deleteAfterSync.value },
                        keepDays = { settings.keepDays.value },
                        lengthOf = ::audioLength,
                        fullSync = { settings.fullSync.value },
                    ).also { instance = it }
                }
            }
    }
}
