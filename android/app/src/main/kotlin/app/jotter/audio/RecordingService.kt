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
import app.jotter.data.MicPreset
import app.jotter.data.SettingsStore
import app.jotter.data.WearInbox
import app.jotter.data.WearProcessWorker
import app.jotter.speech.LivePreview
import app.jotter.widget.Widgets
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
    private var channels = 1
    private var micSetup = ""
    private var focus: AudioFocusRequest? = null
    private var muted = false
    private var silentTicks = 0
    private var pausedByCall = false
    private var preview: LivePreview? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_START -> start()
            ACTION_TOGGLE -> toggle()
            ACTION_PAUSE -> togglePause()
            ACTION_STOP -> finish(keep = true)
            ACTION_DISCARD -> finish(keep = false)
        }
        stopIfIdle()
        return START_NOT_STICKY
    }

    /**
     * The tap on a home screen widget: starts a recording, or stops and saves the one that runs. The widget only sends this
     * while the microphone is allowed; should that have been taken away since it was drawn, the app opens and asks again.
     */
    private fun toggle() {
        if (recorder != null) { finish(keep = true); return }
        if (!Widgets.micAllowed(this)) {
            showWithoutMicrophone()
            runCatching { startActivity(Widgets.recordInApp(this)) }
            Widgets.updateAll(this)   // from now on the widgets open the app
            return
        }
        Recorder.failed.value = false
        start()
    }

    /**
     * The widget starts this service as a foreground service, and Android ends the app when such a service stops without ever
     * having shown its notification. When it cannot be shown as a microphone service (permission taken away, or the system
     * refuses the microphone to this start), it is shown for a moment as a short service, which needs no permission.
     */
    private fun showWithoutMicrophone() {
        if (Build.VERSION.SDK_INT >= 34 && saving == 0) {
            runCatching { ServiceCompat.startForeground(this, NOTIFICATION_ID, notification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_SHORT_SERVICE) }
        }
    }

    private fun start() {
        if (recorder != null) return
        var shown = false
        try {
            val type = if (Build.VERSION.SDK_INT >= 30) ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE else 0
            ServiceCompat.startForeground(this, NOTIFICATION_ID, notification(), type)
            shown = true
            settings = SettingsStore(this).load()
            val dir = File(filesDir, "recording").apply { mkdirs() }
            val began = System.currentTimeMillis()
            val mics = MicChannels(this)
            micSetup = runCatching { mics.setup(settings.micPreset) }.getOrDefault(settings.micPreset.id)
            // Only a recording with the live preview is written as a stream; every other one is made as ever.
            var live = settings.livePreview && runCatching { LivePreview.ready(this) }.getOrDefault(false)
            recorder = try {
                startRecorder(mics, take(dir, began, live), live)
            } catch (e: Exception) {
                if (!live) throw e
                Log.w(TAG, "No recording as a stream here: ${e.message}")
                live = false
                startRecorder(mics, take(dir, began, live), live)
            }
            silentTicks = 0
            pausedByCall = false
            Recorder.warning.value = null
            Recorder.state.value = RecorderState(active = true, startedAt = System.currentTimeMillis())
            tick()
            // Extra to the recording: whatever goes wrong with it, the recording runs on.
            if (settings.livePreview) preview = runCatching { LivePreview.start(this, settings.previewLanguage, file!!) }.getOrNull()
        } catch (e: Exception) {
            Log.w(TAG, "Cannot start recording: ${e.message}")
            Recorder.failed.value = true
            if (!shown) showWithoutMicrophone()
            recorder?.release()
            recorder = null
            file?.let { it.delete(); release(it) }
            file = null
            restoreDevice()
            Recorder.state.value = RecorderState()
        }
    }

    /** The file of the recording that begins; one from a try that failed goes. */
    private fun take(dir: File, began: Long, live: Boolean): File {
        file?.let { it.delete(); Recorder.inUse -= it.name }
        val next = File(dir, "$began." + if (live) LiveRecording.EXT else "m4a")
        // Before the files exist: they are never taken for leftovers. A stream becomes an .m4a in the end.
        Recorder.inUse += next.name
        Recorder.inUse += "$began.m4a"
        file = next
        return next
    }

    /** In stereo when the microphone delivers it, see [MicChannels]. */
    private fun startRecorder(mics: MicChannels, target: File, live: Boolean): MediaRecorder {
        channels = mics.wanted(micSetup)
        return try {
            startRecorder(target, live).also { if (channels == 2) runCatching { mics.stereoStarted(micSetup) } }
        } catch (e: Exception) {
            if (channels == 1) throw e
            Log.w(TAG, "No recording in stereo here: ${e.message}")
            target.delete()
            channels = 1
            // Only when mono works: a microphone that is in use fails both ways and says nothing about stereo.
            startRecorder(target, live).also { runCatching { mics.stereoFailed(micSetup) } }
        }
    }

    private fun startRecorder(target: File, live: Boolean): MediaRecorder {
        @Suppress("DEPRECATION")
        val next = if (Build.VERSION.SDK_INT >= 31) MediaRecorder(this) else MediaRecorder()
        try {
            next.setAudioSource(audioSource(settings))
            next.setOutputFormat(if (live) MediaRecorder.OutputFormat.AAC_ADTS else MediaRecorder.OutputFormat.MPEG_4)
            next.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            next.setAudioChannels(channels)
            next.setAudioSamplingRate(settings.sampleRate)
            next.setAudioEncodingBitRate(settings.bitRate)
            next.setOutputFile(target.absolutePath)
            next.prepare()
            if (focus == null) takeAudioFocus()
            if (!muted) silenceRinger()
            next.start()
            return next
        } catch (e: Exception) {
            next.release()
            throw e
        }
    }

    /** The source behind a [MicPreset]; MediaRecorder applies the platform's processing for that source. */
    private fun audioSource(s: JotterSettings) = when (s.micPreset) {
        MicPreset.Voice -> MediaRecorder.AudioSource.VOICE_RECOGNITION
        MicPreset.Meeting -> MediaRecorder.AudioSource.CAMCORDER
        MicPreset.Music -> if (unprocessedSupported()) MediaRecorder.AudioSource.UNPROCESSED else MediaRecorder.AudioSource.MIC
    }

    private fun unprocessedSupported() =
        getSystemService(AudioManager::class.java).getProperty(AudioManager.PROPERTY_SUPPORT_AUDIO_SOURCE_UNPROCESSED) == "true"

    private fun takeAudioFocus() {
        if (!settings.pauseOthersRecording) return
        val request = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT)
            .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build())
            .setOnAudioFocusChangeListener { }
            .build()
        focus = request
        getSystemService(AudioManager::class.java).requestAudioFocus(request)
    }

    /** Silences calls and notifications while recording; see [RingerGuard]. */
    private fun silenceRinger() {
        if (!settings.silenceDevice) return
        RingerGuard.mute(this)
        muted = true
    }

    private fun restoreDevice() {
        val audio = getSystemService(AudioManager::class.java)
        focus?.let { audio.abandonAudioFocusRequest(it) }
        focus = null
        if (muted) RingerGuard.recover(this)
        muted = false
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
                Recorder.state.update { it.copy(elapsedMs = it.elapsedMs + passed, levels = (it.levels + level).takeLast(LEVELS), levelCount = it.levelCount + 1) }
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
        runCatching { if (paused) r.resume() else r.pause() }.onSuccess {
            preview?.paused = !paused
            Recorder.state.update { it.copy(paused = !paused) }
        }
    }

    private fun finish(keep: Boolean) {
        val r = recorder ?: return
        recorder = null
        ticker?.cancel()
        preview?.stop()
        preview = null
        val startedAt = Recorder.state.value.startedAt
        val elapsed = Recorder.state.value.elapsedMs
        // stop() throws when nothing was captured yet; such a file is unusable. A stream is good up to where it ends.
        val usable = runCatching { r.stop() }.isSuccess || (file?.extension == LiveRecording.EXT && elapsed >= 1000)
        r.release()
        restoreDevice()
        Recorder.state.value = RecorderState()
        val recorded = file ?: return
        file = null
        if (!keep || !usable) {
            recorded.delete()
            release(recorded)
            if (keep) Recorder.failed.value = true
            return
        }
        val (stereo, setup) = (channels == 2) to micSetup   // the next recording may start while this one is saved
        saving++
        scope.launch {
            val sound = withContext(Dispatchers.IO) { finished(recorded) }
            if (sound != null) {
                if (settings.audioLossCheck && elapsed - withContext(Dispatchers.IO) { durationOf(sound) } > LOSS_TOLERANCE_MS) {
                    Recorder.warning.value = RecordWarning.TooShort
                }
                withContext(Dispatchers.IO) {
                    if (stereo) MicChannels(applicationContext).check(sound, setup)
                    val start = LocalDateTime.ofInstant(Instant.ofEpochMilli(startedAt), ZoneId.systemDefault())
                    runCatching { WearInbox(applicationContext).storeLocal(start, sound) }
                        .onFailure { Log.w(TAG, "Cannot save the recording: ${it.message}"); Recorder.failed.value = true }
                }
            }
            release(recorded)   // should saving have failed, the file is still there and is picked up later
            Recorder.saved.update { it + 1 }
            // Recorded from a widget while the app is not running: nothing else would transcribe and sync the recording.
            WearProcessWorker.onRecorded(applicationContext)
            saving--
            stopIfIdle()
        }
    }

    /** The finished recording as an .m4a; null when it has no sound or could not be made into one (then it is tried again later). */
    private fun finished(recorded: File): File? {
        if (recorded.extension != LiveRecording.EXT) return recorded
        val made = runCatching { LiveRecording.toM4a(applicationContext, recorded) }
            .onSuccess { if (it == null) recorded.delete() }
            .onFailure { Log.w(TAG, "Cannot finish the recording: ${it.message}") }
            .getOrNull()
        if (made == null) Recorder.failed.value = true
        return made
    }

    private fun release(recorded: File) {
        Recorder.inUse -= recorded.name
        Recorder.inUse -= recorded.nameWithoutExtension + ".m4a"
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
            .setSmallIcon(R.drawable.ic_stat_feather)
            .setContentTitle(getString(R.string.recording_notification))
            .setContentIntent(open)
            .addAction(0, getString(R.string.stop_recording), stop)
            .setOngoing(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
    }

    companion object {
        const val ACTION_START = "app.jotter.record.START"
        /** From a home screen widget: start, or stop and save when a recording runs. */
        const val ACTION_TOGGLE = "app.jotter.record.TOGGLE"
        const val ACTION_PAUSE = "app.jotter.record.PAUSE"
        const val ACTION_STOP = "app.jotter.record.STOP"
        const val ACTION_DISCARD = "app.jotter.record.DISCARD"
        private const val CHANNEL = "recording"
        private const val NOTIFICATION_ID = 1
        private const val LEVELS = 140   // as many bars as the widest recording page shows
        private const val SILENT_TICKS = 100
        private const val LOSS_TOLERANCE_MS = 3_000L
        private const val TAG = "JotterRecorder"
    }
}
