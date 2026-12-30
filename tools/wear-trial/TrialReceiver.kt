package app.jotter.wear

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.BroadcastReceiver
import android.content.ComponentName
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
            when (mode) {
                "worker" -> ReceiveWorker.awake(app) { read() }
                "job" -> {
                    val r = app.getSystemService(JobScheduler::class.java).schedule(
                        JobInfo.Builder(1_000_000_007, ComponentName(app, TrialJob::class.java)).setExpedited(true).build())
                    Log.i("JotterTrial", "scheduled $r"); read()
                }
                else -> read()
            }
            Log.i("JotterTrial", "$mode done")
        }.start()
    }
}

class TrialJob : JobService() {
    override fun onStartJob(p: JobParameters): Boolean { Log.i("JotterTrial", "job started"); return true }
    override fun onStopJob(p: JobParameters): Boolean { Log.i("JotterTrial", "job stopped ${p.stopReason}"); return false }
}
