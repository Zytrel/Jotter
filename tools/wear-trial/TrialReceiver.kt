package app.jotter.wear

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.util.Log

/** Temporary, only in the trial build: reads for 60 s like a transfer whose service was unbound. */
class TrialReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val app = context.applicationContext
        val mode = intent.getStringExtra("mode") ?: "none"
        Thread {
            val read = { for (i in 1..60) { Log.i("JotterTrial", "$mode tick $i"); Thread.sleep(1000) } }
            if (mode == "worker") TransferWorker.awake(app) { read() } else read()
        }.start()
    }
}
