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
    private var startedAt = 0L

    val isRecording: Boolean get() = recorder != null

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
            startedAt = SystemClock.elapsedRealtime()
            true
        } catch (e: Exception) {
            r.release()
            store.discard(target)
            false
        }
    }

    /** Elapsed recording time in milliseconds. */
    fun elapsedMs(): Long = if (recorder == null) 0L else SystemClock.elapsedRealtime() - startedAt

    /** Stops and queues the note. Returns false when nothing usable was recorded. */
    fun stop(): Boolean {
        val r = recorder ?: return false
        val target = file ?: return false
        val noteId = id ?: return false
        val duration = elapsedMs()
        recorder = null
        file = null
        id = null
        return try {
            r.stop()
            r.release()
            store.commit(noteId, target, duration)
            true
        } catch (e: RuntimeException) {
            // MediaRecorder.stop() throws when it was stopped immediately after start.
            r.release()
            store.discard(target)
            false
        }
    }

    private companion object {
        const val MAX_DURATION_MS = 60 * 60 * 1000
    }
}
