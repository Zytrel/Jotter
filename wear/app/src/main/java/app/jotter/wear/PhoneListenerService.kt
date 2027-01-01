package app.jotter.wear

import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.CapabilityInfo
import com.google.android.gms.wearable.ChannelClient
import com.google.android.gms.wearable.DataEvent
import com.google.android.gms.wearable.DataEventBuffer
import com.google.android.gms.wearable.MessageEvent
import com.google.android.gms.wearable.Wearable
import com.google.android.gms.wearable.WearableListenerService

/**
 * Handles the phone's ack (delete the note), titles, transcripts, edited recordings and deletions coming back, the look set there, and the phone becoming
 * reachable (send queued notes).
 */
class PhoneListenerService : WearableListenerService() {
    override fun onMessageReceived(event: MessageEvent) {
        if (event.path == Protocol.TEXT_PATH) return takeText(event)
        if (event.path == Protocol.TEXTS_PATH) return takeTexts(event)
        if (event.path == Protocol.APP_ASK_PATH) return WatchUpdate.get(this).report()
        if (event.path == Protocol.MIRRORED_PATH) return WatchSettings.get(this).setMirrorTold(String(event.data, Charsets.UTF_8).trim())
        val id = String(event.data, Charsets.UTF_8).trim()
        // An empty payload is the answer to an optional ping, not an ack.
        if (id.isEmpty()) return
        when (event.path) {
            Protocol.ACK_PATH -> {
                NoteStore.get(this).acknowledge(id)
                WatchUpdate.get(this).nudge()
            }
            Protocol.ERASED_PATH -> NoteStore.get(this).erased(id)
            Protocol.OFFER_PATH -> when (NoteStore.get(this).answerOffer(id)) {
                Offer.WANT -> reply(event.sourceNodeId, Protocol.WANT_PATH, id)
                Offer.GONE -> reply(event.sourceNodeId, Protocol.GONE_PATH, id)
                Offer.DROPPED -> reply(event.sourceNodeId, Protocol.DROPPED_PATH, id)
                Offer.LATER -> {}   // open in the player or not confirmed yet: the phone offers it again
            }
            // Not answered while the recording still waits to be handed over: the phone says it again.
            Protocol.DELETE_PATH -> if (NoteStore.get(this).deletedOnPhone(id)) reply(event.sourceNodeId, Protocol.GONE_PATH, id)
        }
    }

    /** The look set in the phone app. When the phone app is removed, the watch keeps the last one. */
    override fun onDataChanged(events: DataEventBuffer) {
        events.filter { it.type == DataEvent.TYPE_CHANGED && it.dataItem.uri.path == Protocol.LOOK_PATH }
            .forEach { event -> event.dataItem.data?.let { LookStore.get(this).take(String(it, Charsets.UTF_8)) } }
    }

    private fun takeText(event: MessageEvent) {
        val update = TextUpdate.parse(String(event.data, Charsets.UTF_8)) ?: return
        val store = NoteStore.get(this)
        val taken = try { store.setText(update, soon = true) } catch (_: java.io.IOException) { return }
        if (taken) {
            reply(event.sourceNodeId, Protocol.TEXTED_PATH, "${update.id} ${TextBatch.sha256(event.data)}")
        } else if (!store.awaitsErase(update.id)) {
            reply(event.sourceNodeId, Protocol.GONE_PATH, update.id)
        }
    }

    /** Many at once, one answer for all of them. The list is drawn anew once, shortly after the last one ([NoteStore.setText]). */
    private fun takeTexts(event: MessageEvent) {
        val items = TextBatch.parse(String(event.data, Charsets.UTF_8)) ?: return
        val store = NoteStore.get(this)
        val answer = TextBatch.answer(items, take = { store.setText(it, soon = true) }, silent = store::awaitsErase)
        if (answer.isNotEmpty()) reply(event.sourceNodeId, Protocol.TEXTS_DONE_PATH, answer)
    }

    override fun onChannelOpened(channel: ChannelClient.Channel) {
        if (channel.path != Protocol.REPLACE_PATH && channel.path != Protocol.UPDATE_PATH) return
        TransferWorker.awake(this) { receive(channel) }
    }

    private fun receive(channel: ChannelClient.Channel) {
        // Callbacks run on a worker thread of the service; blocking here is the documented way to read the stream.
        val client = Wearable.getChannelClient(this)
        try {
            Tasks.await(client.getInputStream(channel)).use { input ->
                if (channel.path == Protocol.UPDATE_PATH) return WatchUpdate.get(this).receive(input)
                val header = Replacement.read(input) ?: return
                if (NoteStore.get(this).replace(header, input)) reply(channel.nodeId, Protocol.REPLACED_PATH, "${header.id} ${header.sha256}")
            }
        } catch (e: Exception) {
            // The old recording is untouched and the phone offers the new one again. An app that broke off is not installed.
            android.util.Log.w("Jotter", "Receiving from the phone failed: ${e.message}")
        } finally {
            runCatching { Tasks.await(client.close(channel)) }
        }
    }

    private fun reply(node: String, path: String, payload: String) {
        runCatching { Tasks.await(Wearable.getMessageClient(this).sendMessage(node, path, payload.toByteArray(Charsets.UTF_8))) }
    }

    override fun onCapabilityChanged(info: CapabilityInfo) {
        if (info.name == Protocol.PHONE_CAPABILITY && info.nodes.isNotEmpty()) {
            SendWorker.phoneReachable(this)
            PhoneErase.send(this)   // what the phone has not heard yet; with nothing waiting it is not contacted
        }
    }
}
