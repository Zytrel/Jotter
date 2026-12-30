package app.jotter

import android.util.Log
import app.jotter.core.WearHeader
import app.jotter.core.WearReplace
import app.jotter.core.WearUpdate
import app.jotter.data.TransferWorker
import app.jotter.data.WatchCopies
import app.jotter.data.WatchReturn
import app.jotter.data.WearInbox
import app.jotter.update.WatchUpdater
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.ChannelClient
import com.google.android.gms.wearable.MessageEvent
import com.google.android.gms.wearable.Wearable
import com.google.android.gms.wearable.WearableListenerService
import java.io.File
import java.io.FileOutputStream
import java.io.InputStream

/** Receives recordings from the Wear OS app, see docs/wear-protocol.md. */
class JotterWearListenerService : WearableListenerService() {

    override fun onChannelOpened(channel: ChannelClient.Channel) {
        if (channel.path != PATH) return
        TransferWorker.awake(this) { receive(channel) }
    }

    private fun receive(channel: ChannelClient.Channel) {
        // Callbacks run on a worker thread of the service; blocking here is the documented way to read the stream.
        val client = Wearable.getChannelClient(this)
        val inbox = WearInbox(this)
        var partial: File? = null
        try {
            val input = Tasks.await(client.getInputStream(channel))
            input.use {
                val header = WearHeader.parse(readLine(it))
                if (inbox.alreadyReceived(header.id)) {
                    app.jotter.data.WearProcessWorker.onReceived(this)   // the earlier run may have been cut off before it started the processing
                    ack(channel.nodeId, header.id)   // a retry of something already stored
                    return
                }
                val part = inbox.tempFile(header.id).also { f -> partial = f }
                copyExactly(it, part, header.size)
                inbox.store(header, part, channel.nodeId)
                partial = null
                // Stored: processing starts whether or not the watch hears about it (a failed ack makes the watch send it again,
                // which is then recognized, see above).
                app.jotter.data.WearProcessWorker.onReceived(this)
                ack(channel.nodeId, header.id)
            }
        } catch (e: Exception) {
            // No ack: the watch keeps the recording and retries.
            Log.w(TAG, "Receiving a recording failed: ${e.message}")
            partial?.delete()
        } finally {
            runCatching { Tasks.await(client.close(channel)) }
        }
    }

    /** The watch's answers about recordings it kept, and its request to look for changes. */
    override fun onMessageReceived(event: MessageEvent) {
        val payload = String(event.data, Charsets.UTF_8).trim()
        when (event.path) {
            WearUpdate.STATE_PATH -> WatchUpdater.get(this).heard(event.sourceNodeId, payload)
            WearReplace.CHECK_PATH -> WatchReturn.request(this)
            WearReplace.ERASE_PATH -> app.jotter.data.WatchEraser.request(this, event.sourceNodeId, payload)
            WearReplace.WANT_PATH -> WatchReturn.deliver(this, payload)
            WearReplace.FETCH_PATH -> WatchReturn.deliver(this, payload, asked = true)
            WearReplace.DROPPED_PATH -> WatchCopies(this).delivered(payload, "")
            WearReplace.MIRROR_PATH -> WatchReturn.mirror(this, event.sourceNodeId, on = payload == "1")
            WearReplace.GONE_PATH -> WatchCopies(this).forget(payload)
            WearReplace.TEXTS_DONE_PATH -> WatchCopies(this).let { copies ->
                for ((id, sha) in WearReplace.parseTextsDone(payload)) if (sha == null) copies.forget(id) else copies.textDelivered(id, sha)
            }
            WearReplace.TEXTED_PATH -> WearReplace.parseReplaced(payload)?.let { (id, sha) -> WatchCopies(this).textDelivered(id, sha) }
            WearReplace.REPLACED_PATH -> WearReplace.parseReplaced(payload)?.let { (id, sha) -> WatchCopies(this).delivered(id, sha) }
        }
    }

    private fun ack(nodeId: String, id: String) {
        Tasks.await(Wearable.getMessageClient(this).sendMessage(nodeId, ACK_PATH, id.toByteArray(Charsets.UTF_8)))
    }

    private fun readLine(input: InputStream): String {
        val buf = java.io.ByteArrayOutputStream()
        while (true) {
            val b = input.read()
            require(b >= 0) { "Channel ended inside the header" }
            if (b == '\n'.code) break
            buf.write(b)
            require(buf.size() <= MAX_HEADER) { "Header too long" }
        }
        return buf.toString(Charsets.UTF_8.name())
    }

    private fun copyExactly(input: InputStream, target: File, size: Long) {
        FileOutputStream(target).use { out ->
            val buffer = ByteArray(64 * 1024)
            var left = size
            while (left > 0) {
                val n = input.read(buffer, 0, minOf(buffer.size.toLong(), left).toInt())
                require(n >= 0) { "Channel ended after ${size - left} of $size bytes" }
                out.write(buffer, 0, n)
                left -= n
            }
            out.fd.sync()
        }
    }

    companion object {
        const val PATH = "/jotter/recording/v1"
        const val ACK_PATH = "/jotter/ack/v1"
        private const val MAX_HEADER = 4096
        private const val TAG = "JotterWear"
    }
}
