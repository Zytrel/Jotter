package app.jotter.wear

import android.content.Context
import com.google.android.gms.wearable.Node
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.tasks.await

object Protocol {
    const val PHONE_CAPABILITY = "jotter_phone_receiver"
    const val NOTE_PATH = "/jotter/recording/v1"
    const val ACK_PATH = "/jotter/ack/v1"
}

/** Sends queued notes to the phone over a Data Layer channel (docs/wear-protocol.md). */
class NoteSender(private val context: Context) {
    private val store = NoteStore.get(context)

    /** Result of one send pass. */
    enum class Outcome { NOTHING_PENDING, PHONE_UNREACHABLE, SENT_AWAITING_ACK, FAILED }

    suspend fun sendPending(force: Boolean = false): Outcome {
        val notes = store.pending()
        if (notes.isEmpty()) {
            store.setSendStatus(SendStatus.IDLE)
            return Outcome.NOTHING_PENDING
        }
        val node = runCatching { findPhone() }.getOrNull()
        if (node == null) {
            store.setSendStatus(SendStatus.PHONE_UNREACHABLE)
            return Outcome.PHONE_UNREACHABLE
        }
        val now = System.currentTimeMillis()
        var failed = false
        for (note in notes) {
            // Recently sent notes are waiting for the ack; do not flood the phone with duplicates.
            if (!force && now - note.lastSentAt < RESEND_AFTER_MS) continue
            try {
                send(node, note)
                store.markSent(note)
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e   // the worker was stopped: no further notes, and no "failed" status for them
            } catch (e: Exception) {
                failed = true
            }
        }
        store.setSendStatus(if (failed) SendStatus.FAILED else SendStatus.AWAITING_ACK)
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
                out.write(note.header.encode(note.audio.length()))
                note.audio.inputStream().use { it.copyTo(out) }
                out.flush()
            }
        } finally {
            channels.close(channel).await()
        }
    }

    companion object {
        private const val RESEND_AFTER_MS = 2 * 60 * 1000L
    }
}
