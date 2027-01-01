package app.jotter.wear

import android.content.Context
import android.media.MediaRecorder
import android.os.Build
import android.os.SystemClock
import java.io.File

/** Records mono AAC (MP4 container) at a size that is cheap to send over Bluetooth. */
class VoiceRecorder(
    private val context: Context,
    private val store: NoteStore,
    private val onLimitReached: () -> Unit,
) {
    private var recorder: MediaRecorder? = null
    private var file: File? = null
    private var id: String? = null
    private var segmentStart = 0L
    private var accumulated = 0L
    private var paused = false

    val isPaused: Boolean get() = paused

    fun start(): Boolean {
        if (recorder != null) return true
        val newId = store.newId()
        val target = store.newRecordingFile(newId)
        @Suppress("DEPRECATION")
        val r = if (Build.VERSION.SDK_INT >= 31) MediaRecorder(context) else MediaRecorder()
        return try {
            r.setAudioSource(MediaRecorder.AudioSource.MIC)
            r.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            r.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            r.setAudioChannels(1)
            r.setAudioSamplingRate(16_000)
            r.setAudioEncodingBitRate(64_000)
            r.setOutputFile(target.absolutePath)
            // A forgotten recording must not run until the battery is empty.
            r.setMaxDuration(MAX_DURATION_MS)
            r.setOnInfoListener { _, what, _ ->
                if (what == MediaRecorder.MEDIA_RECORDER_INFO_MAX_DURATION_REACHED) onLimitReached()
            }
            r.prepare()
            r.start()
            recorder = r
            file = target
            id = newId
            segmentStart = SystemClock.elapsedRealtime()
            accumulated = 0L
            paused = false
            true
        } catch (e: Exception) {
            r.release()
            store.discard(target)
            false
        }
    }

    /** Recorded time in milliseconds, without the time spent paused. */
    fun elapsedMs(): Long = when {
        recorder == null -> 0L
        paused -> accumulated
        else -> accumulated + SystemClock.elapsedRealtime() - segmentStart
    }

    fun pause(): Boolean {
        val r = recorder ?: return false
        if (paused) return true
        return try {
            r.pause()
            accumulated += SystemClock.elapsedRealtime() - segmentStart
            paused = true
            true
        } catch (e: RuntimeException) {
            false
        }
    }

    fun resume(): Boolean {
        val r = recorder ?: return false
        if (!paused) return true
        return try {
            r.resume()
            segmentStart = SystemClock.elapsedRealtime()
            paused = false
            true
        } catch (e: RuntimeException) {
            false
        }
    }

    /** Stops and throws the recording away. */
    fun cancel() {
        val r = recorder ?: return
        val target = file
        recorder = null
        file = null
        id = null
        try {
            r.stop()
        } catch (e: RuntimeException) {
            // Nothing usable was recorded; the file is deleted anyway.
        }
        r.release()
        if (target != null) store.discard(target)
    }

    /** Stops and queues the note. Returns false when nothing usable was recorded. */
    fun stop(): Boolean {
        val r = recorder ?: return false
        val target = file ?: return false
        val noteId = id ?: return false
        val duration = elapsedMs()
        recorder = null
        file = null
        id = null
        try {
            r.stop()
        } catch (e: RuntimeException) {
            // MediaRecorder.stop() throws when it was stopped immediately after start.
            store.discard(target)
            return false
        } finally {
            r.release()
        }
        // A storage failure after a successful stop leaves the recorded file, NoteStore.tidy queues it later.
        return try { store.commit(noteId, target, duration) } catch (_: java.io.IOException) { false }
    }

    companion object {
        /** No recording runs longer than this. */
        const val MAX_DURATION_MS = 60 * 60 * 1000
    }
}
