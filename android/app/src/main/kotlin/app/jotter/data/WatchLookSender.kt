package app.jotter.data

import android.content.Context
import android.util.Log
import app.jotter.core.WatchLook
import com.google.android.gms.wearable.PutDataRequest
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.tasks.await

/**
 * Tells the watch app about theme, own colors and style ([WatchLook]). As a data item, not as a message: Google Play services keep
 * it and pass it on when the watch comes within reach, and saying the same again reaches nobody.
 */
object WatchLookSender {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var sending: Job? = null

    /** Waits a moment, so that trying out colors does not send each of them. */
    @Synchronized
    fun send(context: Context) {
        val app = context.applicationContext
        val before = sending
        before?.cancel()
        sending = scope.launch {
            delay(WAIT_MS)
            before?.join()   // never an older look after a newer one
            try {
                val s = SettingsStore(app).load()
                val data = WatchLook.payload(s.theme, s.look, s.colors).toByteArray(Charsets.UTF_8)
                Wearable.getDataClient(app).putDataItem(PutDataRequest.create(WatchLook.PATH).setData(data).setUrgent()).await()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                // No Google Play services, or none for watches: there is no watch to tell. The next start of the app tries again.
                Log.i("JotterWear", "The look was not passed on: ${e.message}")
            }
        }
    }

    private const val WAIT_MS = 600L
}
