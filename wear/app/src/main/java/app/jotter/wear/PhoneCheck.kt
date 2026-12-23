package app.jotter.wear

import android.content.Context
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.CapabilityClient
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import java.util.concurrent.TimeUnit

/**
 * Asks the phone to look whether the title, transcript or audio of a recording kept here has changed (docs/wear-protocol.md).
 * The phone looks by itself after every change on its side, but not again for a watch that was out of reach then, or for a
 * recording that was open in the player.
 */
object PhoneCheck {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    /** Opening the app asks; coming back to it within this time does not ask again. */
    private const val PAUSE_MS = 60_000L

    @Volatile
    private var askedAt = 0L

    /** Returns at once. With [now] the pause since the last question does not count. */
    fun ask(context: Context, now: Boolean = false) {
        val app = context.applicationContext
        val time = System.currentTimeMillis()
        if (!wanted(askedAt, time, now)) return
        askedAt = time
        scope.launch {
            val store = NoteStore.get(app)
            store.refresh()   // the list starts empty
            // Only the copies of sent recordings can change; without one the phone has nothing to say.
            if (store.notes.value.none { it.sent }) return@launch
            runCatching {
                val nodes = Tasks.await(
                    Wearable.getCapabilityClient(app).getCapability(Protocol.PHONE_CAPABILITY, CapabilityClient.FILTER_REACHABLE),
                    10, TimeUnit.SECONDS,
                ).nodes
                val phone = nodes.firstOrNull { it.isNearby } ?: nodes.firstOrNull() ?: return@launch
                // An older phone app does not listen on this path and loses nothing.
                Tasks.await(Wearable.getMessageClient(app).sendMessage(phone.id, Protocol.CHECK_PATH, ByteArray(0)), 10, TimeUnit.SECONDS)
            }
        }
    }

    internal fun wanted(askedAt: Long, time: Long, now: Boolean) = now || time - askedAt >= PAUSE_MS || time < askedAt
}
