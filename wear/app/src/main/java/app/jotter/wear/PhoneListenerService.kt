package app.jotter.wear

import com.google.android.gms.wearable.CapabilityInfo
import com.google.android.gms.wearable.MessageEvent
import com.google.android.gms.wearable.WearableListenerService

/** Handles the phone's ack (delete the note) and the phone becoming reachable (send queued notes). */
class PhoneListenerService : WearableListenerService() {
    override fun onMessageReceived(event: MessageEvent) {
        if (event.path != Protocol.ACK_PATH) return
        val id = String(event.data, Charsets.UTF_8).trim()
        // An empty payload is the answer to an optional ping, not an ack.
        if (id.isNotEmpty()) NoteStore.get(this).acknowledge(id)
    }

    override fun onCapabilityChanged(info: CapabilityInfo) {
        if (info.name == Protocol.PHONE_CAPABILITY && info.nodes.isNotEmpty()) {
            SendWorker.enqueue(this, now = true)
        }
    }
}
