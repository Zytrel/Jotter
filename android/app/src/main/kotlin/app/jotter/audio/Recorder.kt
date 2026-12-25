package app.jotter.audio

import android.content.Context
import android.content.Intent
import androidx.core.content.ContextCompat
import kotlinx.coroutines.flow.MutableStateFlow

data class RecorderState(
    val active: Boolean = false,
    val paused: Boolean = false,
    val elapsedMs: Long = 0,
    /** The latest microphone levels, 0..1, oldest first. */
    val levels: List<Float> = emptyList(),
    /** How many levels there were since the start. */
    val levelCount: Int = 0,
    /** Start of the running recording, epoch millis. */
    val startedAt: Long = 0,
)

enum class RecordWarning { NoSound, TooShort, Paused }

/** What the UI sees of [RecordingService], and the commands it takes. */
object Recorder {
    val state = MutableStateFlow(RecorderState())

    /** Counts the saved recordings, so the app can list them. */
    val saved = MutableStateFlow(0)

    /** A warning about the running or the last recording (see [RecordWarning]); the UI clears it. */
    val warning = MutableStateFlow<RecordWarning?>(null)

    /** Set when a recording could not be started or saved; the UI clears it. */
    val failed = MutableStateFlow(false)

    /**
     * The names of the files the service is recording into or saving right now. Every other file in its folder is a leftover
     * of an earlier start of the app (see [app.jotter.data.WearInbox.recoverRecordings]).
     */
    val inUse: MutableSet<String> = java.util.concurrent.ConcurrentHashMap.newKeySet()

    fun start(context: Context) {
        ContextCompat.startForegroundService(context, intent(context, RecordingService.ACTION_START))
    }

    fun togglePause(context: Context) = send(context, RecordingService.ACTION_PAUSE)
    fun stop(context: Context) = send(context, RecordingService.ACTION_STOP)
    fun discard(context: Context) = send(context, RecordingService.ACTION_DISCARD)

    private fun send(context: Context, action: String) {
        context.startService(intent(context, action))
    }

    private fun intent(context: Context, action: String) = Intent(context, RecordingService::class.java).setAction(action)
}
