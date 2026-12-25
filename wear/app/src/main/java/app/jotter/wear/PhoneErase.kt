package app.jotter.wear

import android.content.Context
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.CapabilityClient
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import org.json.JSONObject
import java.util.concurrent.TimeUnit

/**
 * "Full sync": tells the phone that the option is on or off, and which recordings the user deleted on the watch, so that the
 * phone app deletes them too (docs/wear-protocol.md). Each is said again until the phone answers: after a change here, when
 * the app is opened and when the phone comes into reach. With nothing to say the phone is not looked for.
 */
object PhoneErase {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val one = Mutex()

    /** Returns at once. */
    fun send(context: Context) {
        val app = context.applicationContext
        scope.launch { one.withLock { run(app) } }
    }

    private fun run(context: Context) {
        val store = NoteStore.get(context)
        val settings = WatchSettings.get(context)
        val waiting = store.erasures()
        val mode = modeToTell(store.mirrors, settings.mirrorTold)
        if (waiting.isEmpty() && mode == null) return
        runCatching {
            val nodes = Tasks.await(
                Wearable.getCapabilityClient(context).getCapability(Protocol.PHONE_CAPABILITY, CapabilityClient.FILTER_REACHABLE),
                10, TimeUnit.SECONDS,
            ).nodes
            val phone = nodes.firstOrNull { it.isNearby } ?: nodes.firstOrNull() ?: return
            val messages = Wearable.getMessageClient(context)
            // An older phone app does not listen on these paths and loses nothing.
            // The deletions first: the phone must know them before it lists what the watch is missing.
            for (erasure in waiting) Tasks.await(messages.sendMessage(phone.id, Protocol.ERASE_PATH, payload(erasure)), 10, TimeUnit.SECONDS)
            if (mode != null) Tasks.await(messages.sendMessage(phone.id, Protocol.MIRROR_PATH, mode.toByteArray(Charsets.UTF_8)), 10, TimeUnit.SECONDS)
        }
    }

    /** "1" or "0" when the phone does not know what is set here now; a phone that was never told takes it to be off. */
    internal fun modeToTell(mirrors: Boolean, told: String): String? {
        val mode = if (mirrors) "1" else "0"
        return mode.takeIf { it != told && !(told.isEmpty() && !mirrors) }
    }

    /** The start time goes along so that the phone can tell that its file is this recording. */
    internal fun payload(erasure: Erasure): ByteArray =
        JSONObject().put("v", 1).put("id", erasure.id).put("startedAt", erasure.startedAt).toString().toByteArray(Charsets.UTF_8)
}
