package app.jotter.wear

import android.content.Context
import android.content.Intent
import androidx.wear.tiles.TileService
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/** What the app, the tile and the notification show. [startedAt] is wall clock time in milliseconds. */
data class RecordingState(val recording: Boolean = false, val startedAt: Long = 0L, val failed: Boolean = false, val paused: Boolean = false) {
    /** The screen is kept on for a recording (also a paused one, which waits for the user), and for nothing else. */
    val keepsScreenOn: Boolean get() = recording
}

/**
 * The one recording of this process, shared by the activity, the tile and [RecorderService].
 * All calls happen on the main thread.
 */
object Recording {
    private var recorder: VoiceRecorder? = null
    private val _state = MutableStateFlow(RecordingState())
    val state: StateFlow<RecordingState> = _state

    fun elapsedMs(): Long = recorder?.elapsedMs() ?: 0L

    /** Called by [RecorderService] once it is in the foreground. Returns whether a recording is running. */
    fun begin(context: Context): Boolean {
        if (recorder != null) return true
        val app = context.applicationContext
        val next = VoiceRecorder(app, NoteStore.get(app), onLimitReached = { stop(app) })
        val started = next.start()
        if (started) recorder = next
        publish(app, RecordingState(started, if (started) System.currentTimeMillis() else 0L, failed = !started))
        return started
    }

    /** Pauses a running recording and resumes a paused one. */
    fun togglePause(context: Context) {
        val current = recorder ?: return
        val app = context.applicationContext
        val ok = if (current.isPaused) current.resume() else current.pause()
        if (ok) publish(app, _state.value.copy(paused = current.isPaused))
    }

    /** Throws the running recording away (the X button). */
    fun discard(context: Context) {
        val current = recorder ?: return
        val app = context.applicationContext
        recorder = null
        current.cancel()
        publish(app, RecordingState())
        app.stopService(Intent(app, RecorderService::class.java))
    }

    fun fail(context: Context) = publish(context.applicationContext, RecordingState(failed = true))

    /** Stops, queues the note for the phone and ends the foreground service. Safe to call when idle. */
    fun stop(context: Context) {
        val current = recorder ?: return
        val app = context.applicationContext
        recorder = null
        if (current.stop()) SendWorker.sendNew(app)
        publish(app, RecordingState())
        app.stopService(Intent(app, RecorderService::class.java))
    }

    private fun publish(context: Context, state: RecordingState) {
        _state.value = state
        TileService.getUpdater(context).requestUpdate(RecordTileService::class.java)
    }
}
