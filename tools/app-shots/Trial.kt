package app.jotter.data

import android.app.Application
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.util.Log
import app.jotter.AppScreen
import app.jotter.cloud.Connectivity
import app.jotter.core.DriveSyncReport
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.time.LocalDateTime

/** Temporary: a recording "from the watch" and a Drive that only checks the network. */
class TrialReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val app = context.applicationContext
        val done = goAsync()
        Thread {
            TransferWorker.awake(app) {
                val copy = File(app.cacheDir, "trial.m4a")
                File(app.filesDir, "sample.m4a").copyTo(copy, overwrite = true)
                WearInbox(app).storeLocal(LocalDateTime.now(), copy)
                Trial.say("STORED online=${Connectivity.isOnline(app)}")
                WearProcessWorker.onReceived(app)
            }
            done.finish()
        }.start()
    }
}

object Trial {
    fun say(what: String) { Log.i("TRIAL", what) }

    fun drive(app: Application, store: NoteStore): DriveSyncReport {
        // As long as a transcription and an upload take: the network has to be there all the time.
        val began = System.currentTimeMillis()
        var online = false
        var error: Throwable? = null
        while (error == null && System.currentTimeMillis() - began < 24_000) {
            online = Connectivity.isOnline(app)
            error = runCatching {
                val c = URL("https://www.google.com/generate_204?" + System.nanoTime()).openConnection() as HttpURLConnection
                c.useCaches = false; c.connectTimeout = 10_000; c.readTimeout = 10_000
                c.setRequestProperty("Connection", "close")
                try { check(c.responseCode == 204) { "status ${c.responseCode}" } } finally { c.disconnect() }
            }.exceptionOrNull()
            if (error == null) Thread.sleep(2000)
        }
        say((if (error == null) "UPLOADED" else "FAILED") + " online=$online visible=${AppScreen.visible} after=${System.currentTimeMillis() - began} ms files=${store.list().size} ${error ?: ""}")
        if (error != null) throw IOException(error)
        return DriveSyncReport()
    }
}
