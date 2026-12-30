package app.jotter.wear

import android.content.Context
import com.google.android.gms.wearable.Node
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.tasks.await

object Protocol {
    const val PHONE_CAPABILITY = "jotter_phone_receiver"
    const val NOTE_PATH = "/jotter/recording/v1"
    const val ACK_PATH = "/jotter/ack/v1"

    // The way back: an edited recording replaces the kept copy.
    const val OFFER_PATH = "/jotter/offer/v1"
    const val WANT_PATH = "/jotter/want/v1"
    const val GONE_PATH = "/jotter/gone/v1"
    const val REPLACE_PATH = "/jotter/replace/v1"
    const val REPLACED_PATH = "/jotter/replaced/v1"

    // Title and transcript of a kept recording.
    const val TEXT_PATH = "/jotter/text/v1"
    const val TEXTED_PATH = "/jotter/texted/v1"

    /** Phone to watch: several [TEXT_PATH] payloads in one message, answered with one [TEXTS_DONE_PATH] ([TextBatch]). */
    const val TEXTS_PATH = "/jotter/texts/v1"
    const val TEXTS_DONE_PATH = "/jotter/textsdone/v1"

    /** Phone to watch: the recording was deleted there, so the copy kept here goes too. Answered with [GONE_PATH]. */
    const val DELETE_PATH = "/jotter/delete/v1"

    /** Watch to phone: the user deleted this recording here with "Full sync" on, the phone app deletes it too ([PhoneErase]). */
    const val ERASE_PATH = "/jotter/erase/v1"

    /** Phone to watch, payload the id: the phone took note of [ERASE_PATH]; the watch stops saying it. */
    const val ERASED_PATH = "/jotter/erased/v1"

    /** Watch to phone, "1" or "0": "Full sync" is on or off here; the phone answers [MIRRORED_PATH] with the same ([PhoneErase]). */
    const val MIRROR_PATH = "/jotter/mirror/v1"
    const val MIRRORED_PATH = "/jotter/mirrored/v1"

    /** Watch to phone, payload the id: send the audio of this recording now, it is to be played ([PhoneFetch]). */
    const val FETCH_PATH = "/jotter/fetch/v1"

    /** Watch to phone, payload the id, as the answer to an offer: the recording is known here, its audio is not kept. */
    const val DROPPED_PATH = "/jotter/dropped/v1"

    /** Watch to phone: look whether anything changed for the recordings kept here ([PhoneCheck]). */
    const val CHECK_PATH = "/jotter/check/v1"

    // A new version of this app ([WatchUpdate]).
    /** Phone to watch, empty: asks for [APP_PATH]. */
    const val APP_ASK_PATH = "/jotter/appask/v1"
    /** Watch to phone: the version of this app and how far an update is. */
    const val APP_PATH = "/jotter/app/v1"
    /** Phone to watch, a channel: a header line and the APK. */
    const val UPDATE_PATH = "/jotter/update/v1"

    /** Phone to watch, a data item: style and colors ([WatchLook]). */
    const val LOOK_PATH = "/jotter/look/v1"
}

/** Sends queued notes to the phone over a Data Layer channel (docs/wear-protocol.md). */
class NoteSender(private val context: Context) {
    private val store = NoteStore.get(context)

    /** Result of one send pass. */
    enum class Outcome { NOTHING_PENDING, PHONE_UNREACHABLE, SENT_AWAITING_ACK, FAILED }

    /** Passes never overlap (one-time and periodic work could), so a note is not sent by two of them at once. */
    suspend fun sendPending(force: Boolean = false): Outcome = passes.withLock {
        gate.begin()
        try {
            var outcome = sendPass(force)
            // Something came up while it ran (a new recording, the phone back in reach): one more round takes it along. The
            // notes of the round before are not sent again, they wait for their confirmation.
            while (gate.roundDone()) outcome = sendPass(force = false)
            outcome
        } finally {
            gate.end()
            store.sendTracker.stopped()
        }
    }

    private suspend fun sendPass(force: Boolean): Outcome {
        val notes = store.pending()
        if (notes.isEmpty()) {
            store.sendTracker.idle()
            return Outcome.NOTHING_PENDING
        }
        store.sendTracker.sending()
        val node = runCatching { findPhone() }.getOrNull()
        if (node == null) {
            store.sendTracker.unreachable()
            return Outcome.PHONE_UNREACHABLE
        }
        val now = System.currentTimeMillis()
        var failed = false
        for (note in notes) {
            // Recently sent notes are waiting for the ack; do not flood the phone with duplicates.
            if (!force && now - note.lastSentAt < RESEND_AFTER_MS) continue
            // Deleted or confirmed since the pass began.
            if (!store.beginSend(note)) continue
            try {
                send(node, note)
                store.markSent(note)
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e   // the worker was stopped: no further notes, and no "failed" status for them
            } catch (e: Exception) {
                failed = true
            } finally {
                store.endSend()
            }
        }
        store.refresh()
        if (failed) store.sendTracker.failed() else store.sendTracker.sent(store.pendingCount.value)
        return if (failed) Outcome.FAILED else Outcome.SENT_AWAITING_ACK
    }

    private suspend fun findPhone(): Node? {
        val info = Wearable.getCapabilityClient(context)
            .getCapability(Protocol.PHONE_CAPABILITY, com.google.android.gms.wearable.CapabilityClient.FILTER_REACHABLE)
            .await()
        return info.nodes.firstOrNull { it.isNearby } ?: info.nodes.firstOrNull()
    }

    private suspend fun send(node: Node, note: PendingNote) {
        val channels = Wearable.getChannelClient(context)
        val channel = channels.openChannel(node.id, Protocol.NOTE_PATH).await()
        try {
            channels.getOutputStream(channel).await().use { out ->
                out.write(note.header.encode(note.audio.length(), store.keepsSent))
                note.audio.inputStream().use { it.copyTo(out) }
                out.flush()
            }
        } finally {
            channels.close(channel).await()
        }
    }

    companion object {
        private const val RESEND_AFTER_MS = 2 * 60 * 1000L
        private val passes = Mutex()
        private val gate = PassGate()

        /**
         * Asks the pass that is sending right now to go around once more when it is through, so that it is not stopped in the
         * middle of a recording (which then started over from its first byte). False when no pass is running: start one.
         */
        fun takeAlong(): Boolean = gate.askAgain()

        /** True while a pass is delivering notes. */
        val isSending: Boolean get() = passes.isLocked
    }
}
