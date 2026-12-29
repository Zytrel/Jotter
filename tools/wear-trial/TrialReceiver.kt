package app.jotter.wear

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/** Temporary, only in the trial build: takes a file as if the phone had sent it. */
class TrialReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val pending = goAsync()
        Thread {
            try { java.io.File(context.filesDir, intent.getStringExtra("file")!!).inputStream().use { WatchUpdate.get(context).receive(it) } }
            catch (e: Exception) { android.util.Log.e("JotterUpdate", "trial", e) }
            finally { pending.finish() }
        }.start()
    }
}
