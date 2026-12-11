package app.jotter.audio

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.MediaRecorder
import android.os.Build
import android.os.IBinder
import android.os.SystemClock
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import app.jotter.MainActivity
import app.jotter.R
import app.jotter.data.WearInbox
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

/**
 * Records into the app's private storage. A finished recording goes through the inbox of the watch recordings into the audio
 * folder, so it is kept even when the folder is not chosen or not reachable.
 */
class RecordingService : Service() {
    private val scope = MainScope()
    private var recorder: MediaRecorder? = null
    private var file: File? = null
    private var ticker: Job? = null
    private var saving = 0

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_START -> start()
            ACTION_PAUSE -> togglePause()
            ACTION_STOP -> finish(keep = true)
            ACTION_DISCARD -> finish(keep = false)
        }
        stopIfIdle()
        return START_NOT_STICKY
    }

    private fun start() {
        if (recorder != null) return
        try {
            val type = if (Build.VERSION.SDK_INT >= 30) ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE else 0
            ServiceCompat.startForeground(this, NOTIFICATION_ID, notification(), type)
            val dir = File(filesDir, "recording").apply { mkdirs() }
            val target = File(dir, "${System.currentTimeMillis()}.m4a")
            file = target
            @Suppress("DEPRECATION")
            val next = if (Build.VERSION.SDK_INT >= 31) MediaRecorder(this) else MediaRecorder()
            recorder = next
            next.setAudioSource(MediaRecorder.AudioSource.MIC)
            next.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            next.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            next.setAudioChannels(1)
            next.setAudioSamplingRate(44_100)
            next.setAudioEncodingBitRate(Recorder.BIT_RATE)
            next.setOutputFile(target.absolutePath)
            next.prepare()
            next.start()
            Recorder.state.value = RecorderState(active = true, startedAt = System.currentTimeMillis())
            tick()
        } catch (e: Exception) {
            Log.w(TAG, "Cannot start recording: ${e.message}")
            Recorder.failed.value = true
            recorder?.release()
            recorder = null
            file?.delete()
            Recorder.state.value = RecorderState()
        }
    }

    private fun tick() {
        ticker = scope.launch {
            var last = SystemClock.elapsedRealtime()
            while (isActive) {
                delay(100)
                val now = SystemClock.elapsedRealtime()
                val passed = now - last
                last = now
                val r = recorder ?: break
                if (Recorder.state.value.paused) continue
                val level = (r.maxAmplitude / 32767f).coerceIn(0f, 1f)
                Recorder.state.update { it.copy(elapsedMs = it.elapsedMs + passed, levels = (it.levels + level).takeLast(LEVELS)) }
            }
        }
    }

    private fun togglePause() {
        val r = recorder ?: return
        val paused = Recorder.state.value.paused
        runCatching { if (paused) r.resume() else r.pause() }.onSuccess { Recorder.state.update { it.copy(paused = !paused) } }
    }

    private fun finish(keep: Boolean) {
        val r = recorder ?: return
        recorder = null
        ticker?.cancel()
        val startedAt = Recorder.state.value.startedAt
        // stop() throws when nothing was captured yet; such a file is unusable.
        val usable = runCatching { r.stop() }.isSuccess
        r.release()
        Recorder.state.value = RecorderState()
        val recorded = file ?: return
        file = null
        if (!keep || !usable) {
            recorded.delete()
            if (keep) Recorder.failed.value = true
            return
        }
        saving++
        scope.launch {
            withContext(Dispatchers.IO) {
                val start = LocalDateTime.ofInstant(Instant.ofEpochMilli(startedAt), ZoneId.systemDefault())
                runCatching { WearInbox(applicationContext).storeLocal(start, recorded) }
                    .onFailure { Log.w(TAG, "Cannot save the recording: ${it.message}"); Recorder.failed.value = true }
            }
            Recorder.saved.update { it + 1 }
            saving--
            stopIfIdle()
        }
    }

    /** A new recording may run while the last one is still being saved: only stop when both are over. */
    private fun stopIfIdle() {
        if (recorder != null || saving > 0) return
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() {
        // Stopped by the system while recording: keep what is there. A save in progress finishes in its coroutine.
        finish(keep = true)
        super.onDestroy()
    }

    private fun notification(): Notification {
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, getString(R.string.recording_channel), NotificationManager.IMPORTANCE_LOW),
        )
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE,
        )
        val stop = PendingIntent.getService(
            this, 1, Intent(this, RecordingService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE,
        )
        return NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(android.R.drawable.ic_btn_speak_now)
            .setContentTitle(getString(R.string.recording_notification))
            .setContentIntent(open)
            .addAction(0, getString(R.string.stop_recording), stop)
            .setOngoing(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
    }

    companion object {
        const val ACTION_START = "app.jotter.record.START"
        const val ACTION_PAUSE = "app.jotter.record.PAUSE"
        const val ACTION_STOP = "app.jotter.record.STOP"
        const val ACTION_DISCARD = "app.jotter.record.DISCARD"
        private const val CHANNEL = "recording"
        private const val NOTIFICATION_ID = 1
        private const val LEVELS = 60
        private const val TAG = "JotterRecorder"
    }
}
