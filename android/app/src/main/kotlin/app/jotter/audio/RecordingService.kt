package app.jotter.audio

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaCodecList
import android.media.MediaMetadataRetriever
import android.media.MediaRecorder
import android.os.Build
import android.os.IBinder
import android.os.SystemClock
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import app.jotter.MainActivity
import app.jotter.R
import app.jotter.data.JotterSettings
import app.jotter.data.SettingsStore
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
    private var settings = JotterSettings()
    private var focus: AudioFocusRequest? = null
    private var ringerBefore: Int? = null
    private var silentTicks = 0
    private var pausedByCall = false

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
            settings = SettingsStore(this).load()
            val opus = useOpus(settings)
            val dir = File(filesDir, "recording").apply { mkdirs() }
            val target = File(dir, "${System.currentTimeMillis()}.${if (opus) "ogg" else "m4a"}")
            file = target
            @Suppress("DEPRECATION")
            val next = if (Build.VERSION.SDK_INT >= 31) MediaRecorder(this) else MediaRecorder()
            recorder = next
            next.setAudioSource(audioSource(settings))
            if (opus && Build.VERSION.SDK_INT >= 29) {
                next.setOutputFormat(MediaRecorder.OutputFormat.OGG)
                next.setAudioEncoder(MediaRecorder.AudioEncoder.OPUS)
            } else {
                next.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
                next.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            }
            next.setAudioChannels(1)
            next.setAudioSamplingRate(if (opus) opusRate(settings.sampleRate) else settings.sampleRate)
            next.setAudioEncodingBitRate(Recorder.BIT_RATE)
            next.setOutputFile(target.absolutePath)
            next.prepare()
            takeAudioFocus()
            silenceRinger()
            next.start()
            silentTicks = 0
            pausedByCall = false
            Recorder.warning.value = null
            Recorder.state.value = RecorderState(active = true, startedAt = System.currentTimeMillis())
            tick()
        } catch (e: Exception) {
            Log.w(TAG, "Cannot start recording: ${e.message}")
            Recorder.failed.value = true
            recorder?.release()
            recorder = null
            file?.delete()
            restoreDevice()
            Recorder.state.value = RecorderState()
        }
    }

    /** Opus needs Android 10; without an encoder in the device's list it is used only when the user forces it. */
    private fun useOpus(s: JotterSettings): Boolean {
        if (s.format != "ogg" || Build.VERSION.SDK_INT < 29) return false
        if (s.forceFormat) return true
        return MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.any { c -> c.isEncoder && c.supportedTypes.any { it.equals("audio/opus", true) } }
    }

    /** Opus in MediaRecorder takes 8, 12, 16, 24 or 48 kHz: the nearest one at or above the chosen rate. */
    private fun opusRate(rate: Int) = listOf(8_000, 12_000, 16_000, 24_000, 48_000).firstOrNull { it >= rate } ?: 48_000

    /**
     * MediaRecorder has no hook for the noise suppressor or the echo canceller. The platform applies both to the communication
     * source and noise processing to the voice recognition source, so those are picked when the effects are on.
     */
    private fun audioSource(s: JotterSettings) = when {
        s.echoCancellation -> MediaRecorder.AudioSource.VOICE_COMMUNICATION
        s.noiseSuppression -> MediaRecorder.AudioSource.VOICE_RECOGNITION
        s.micSource == "camcorder" -> MediaRecorder.AudioSource.CAMCORDER
        s.micSource == "voice_recognition" -> MediaRecorder.AudioSource.VOICE_RECOGNITION
        s.micSource == "unprocessed" -> MediaRecorder.AudioSource.UNPROCESSED
        else -> MediaRecorder.AudioSource.MIC
    }

    private fun takeAudioFocus() {
        if (!settings.pauseOthersRecording) return
        val request = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT)
            .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build())
            .setOnAudioFocusChangeListener { }
            .build()
        focus = request
        getSystemService(AudioManager::class.java).requestAudioFocus(request)
    }

    /** Vibrate instead of ring: allowed without the do-not-disturb permission. */
    private fun silenceRinger() {
        if (!settings.silenceDevice) return
        val audio = getSystemService(AudioManager::class.java)
        try {
            ringerBefore = audio.ringerMode
            audio.ringerMode = AudioManager.RINGER_MODE_VIBRATE
        } catch (e: SecurityException) {
            ringerBefore = null
        }
    }

    private fun restoreDevice() {
        val audio = getSystemService(AudioManager::class.java)
        focus?.let { audio.abandonAudioFocusRequest(it) }
        focus = null
        ringerBefore?.let { mode -> runCatching { audio.ringerMode = mode } }
        ringerBefore = null
    }

    private fun tick() {
        ticker = scope.launch {
            var last = SystemClock.elapsedRealtime()
            var checks = 0
            while (isActive) {
                delay(100)
                val now = SystemClock.elapsedRealtime()
                val passed = now - last
                last = now
                val r = recorder ?: break
                if (settings.pauseOnCall && ++checks % 10 == 0) checkCall()
                if (Recorder.state.value.paused) continue
                val level = (r.maxAmplitude / 32767f).coerceIn(0f, 1f)
                checkSound(level)
                Recorder.state.update { it.copy(elapsedMs = it.elapsedMs + passed, levels = (it.levels + level).takeLast(LEVELS)) }
            }
        }
    }

    /** A phone call (or a ringing phone) takes the microphone: pause, and leave the resume to the user. */
    private fun checkCall() {
        val mode = getSystemService(AudioManager::class.java).mode
        val busy = mode == AudioManager.MODE_IN_CALL || mode == AudioManager.MODE_RINGTONE
        if (busy && !pausedByCall && !Recorder.state.value.paused) {
            pausedByCall = true
            togglePause()
            Recorder.warning.value = RecordWarning.Paused
        } else if (!busy) {
            pausedByCall = false
        }
    }

    /** Ten seconds of exact silence mean a blocked or taken microphone, not a quiet room. */
    private fun checkSound(level: Float) {
        if (!settings.audioLossCheck) return
        if (level > 0f) {
            silentTicks = 0
            if (Recorder.warning.value == RecordWarning.NoSound) Recorder.warning.value = null
        } else if (++silentTicks == SILENT_TICKS) {
            Recorder.warning.value = RecordWarning.NoSound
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
        val elapsed = Recorder.state.value.elapsedMs
        // stop() throws when nothing was captured yet; such a file is unusable.
        val usable = runCatching { r.stop() }.isSuccess
        r.release()
        restoreDevice()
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
            if (settings.audioLossCheck && elapsed - withContext(Dispatchers.IO) { durationOf(recorded) } > LOSS_TOLERANCE_MS) {
                Recorder.warning.value = RecordWarning.TooShort
            }
            withContext(Dispatchers.IO) {
                val start = LocalDateTime.ofInstant(Instant.ofEpochMilli(startedAt), ZoneId.systemDefault())
                runCatching { WearInbox(applicationContext).storeLocal(start, recorded, settings.alwaysCounter) }
                    .onFailure { Log.w(TAG, "Cannot save the recording: ${it.message}"); Recorder.failed.value = true }
            }
            Recorder.saved.update { it + 1 }
            saving--
            stopIfIdle()
        }
    }

    private fun durationOf(f: File): Long {
        val retriever = MediaMetadataRetriever()
        return try {
            retriever.setDataSource(f.absolutePath)
            retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: Long.MAX_VALUE
        } catch (e: RuntimeException) {
            Long.MAX_VALUE
        } finally {
            retriever.release()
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
        private const val SILENT_TICKS = 100
        private const val LOSS_TOLERANCE_MS = 3_000L
        private const val TAG = "JotterRecorder"
    }
}
