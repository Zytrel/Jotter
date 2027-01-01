package app.jotter.wear

import android.content.Context
import android.content.Intent
import android.net.Uri
import androidx.wear.remote.interactions.RemoteActivityHelper
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.tasks.await
import kotlinx.coroutines.withContext

/**
 * Opens the Jotter phone app through the Data Layer (docs/wear-protocol.md, "Open on phone"):
 * a remote VIEW intent for `jotter://open`, restricted to the phone's application id.
 */
object OpenOnPhone {
    fun launch(context: Context) {
        val app = context.applicationContext
        CoroutineScope(Dispatchers.Main).launch {
            val ok = runCatching {
                val nodes = withContext(Dispatchers.IO) {
                    Wearable.getCapabilityClient(app)
                        .getCapability(Protocol.PHONE_CAPABILITY, com.google.android.gms.wearable.CapabilityClient.FILTER_REACHABLE)
                        .await().nodes
                }
                val node = nodes.firstOrNull { it.isNearby } ?: nodes.first()
                val intent = Intent(Intent.ACTION_VIEW)
                    .addCategory(Intent.CATEGORY_BROWSABLE)
                    .setData(Uri.parse("jotter://open"))
                    .setPackage(app.packageName)   // phone and watch app share it
                withContext(Dispatchers.IO) { RemoteActivityHelper(app).startRemoteActivity(intent, node.id).get() }
            }.isSuccess
            android.widget.Toast.makeText(
                app,
                if (ok) R.string.opening_on_phone else R.string.phone_not_found,
                android.widget.Toast.LENGTH_SHORT,
            ).show()
        }
    }
}
