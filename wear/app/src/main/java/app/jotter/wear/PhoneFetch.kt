package app.jotter.wear

import android.content.Context
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.CapabilityClient
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.concurrent.TimeUnit

/**
 * "Full sync": asks the phone for the audio of a recording that is listed here without it, when the user plays it. The phone
 * sends it the way it sends an edited recording (docs/wear-protocol.md).
 */
object PhoneFetch {
    /** False when the phone could not be asked. */
    suspend fun ask(context: Context, id: String): Boolean = withContext(Dispatchers.IO) {
        runCatching {
            val nodes = Tasks.await(
                Wearable.getCapabilityClient(context).getCapability(Protocol.PHONE_CAPABILITY, CapabilityClient.FILTER_REACHABLE),
                10, TimeUnit.SECONDS,
            ).nodes
            val phone = nodes.firstOrNull { it.isNearby } ?: nodes.firstOrNull() ?: return@runCatching false
            Tasks.await(Wearable.getMessageClient(context).sendMessage(phone.id, Protocol.FETCH_PATH, id.toByteArray(Charsets.UTF_8)), 10, TimeUnit.SECONDS)
            true
        }.getOrDefault(false)
    }
}
