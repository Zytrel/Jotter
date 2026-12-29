package app.jotter.wear

import android.content.Context
import android.content.Intent
import android.os.PowerManager
import androidx.wear.tiles.TileService
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/**
 * What the app, the tile and the notification show. [startedAt] is wall clock time in milliseconds. [updating]: it [failed]
 * because the app is just being updated.
 */
data class RecordingState(val recording: Boolean = false, val startedAt: Long = 0L, val failed: Boolean = false, val paused: Boolean = false, val updating: Boolean = false) {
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

    /** Held while a recording runs and the tile shows it, see [keepScreenOnForTile]. */
    private var screenLock: PowerManager.WakeLock? = null

    /** A start from the tile sets this before the recording runs; [begin] then keeps the screen on. Cleared when the start fails. */
    private var startedFromTile = false

    /** Tells [begin] that the recording about to start comes from the tile, which is on screen. */
    fun startingFromTile(starting: Boolean) {
        startedFromTile = starting
    }

    /**
     * Keeps the screen on while a recording runs and the tile is on screen, as the app does with its own window. The
     * system draws a tile and gives it no way to do that, so the app holds a screen wake lock for it. Without a
     * running recording nothing is held, and the lock ends by itself with the longest possible recording.
     */
    fun keepScreenOnForTile(context: Context, on: Boolean) {
        if (on && _state.value.keepsScreenOn) {
            if (screenLock != null) return
            val power = context.applicationContext.getSystemService(PowerManager::class.java)
            // Deprecated for activities, which have FLAG_KEEP_SCREEN_ON. A tile has no window of its own.
            @Suppress("DEPRECATION")
            val lock = power.newWakeLock(PowerManager.SCREEN_BRIGHT_WAKE_LOCK, "jotter:tile-recording")
            lock.setReferenceCounted(false)
            lock.acquire(VoiceRecorder.MAX_DURATION_MS + SCREEN_LOCK_MARGIN_MS)
            screenLock = lock
        } else {
            screenLock?.let { if (it.isHeld) it.release() }
            screenLock = null
        }
    }

    fun elapsedMs(): Long = recorder?.elapsedMs() ?: 0L

    /** Called by [RecorderService] once it is in the foreground. Returns whether a recording is running. */
    fun begin(context: Context): Boolean {
        if (recorder != null) return true
        val app = context.applicationContext
        // Android is about to end this app for an update, and the recording with it.
        if (!WatchUpdate.get(app).makeWay()) {
            startedFromTile = false
            publish(app, RecordingState(failed = true, updating = true))
            return false
        }
        val next = VoiceRecorder(app, NoteStore.get(app), onLimitReached = { stop(app) })
        val started = next.start()
        if (started) recorder = next
        val fromTile = startedFromTile
        startedFromTile = false
        publish(app, RecordingState(started, if (started) System.currentTimeMillis() else 0L, failed = !started))
        if (started && fromTile) keepScreenOnForTile(app, true)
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

    /** The update that kept a recording from starting is through or failed, and the app still runs. */
    fun updateOver(context: Context) {
        if (_state.value.updating) publish(context.applicationContext, RecordingState())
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
        if (!state.keepsScreenOn) {
            startedFromTile = false
            keepScreenOnForTile(context, false)
        }
        TileService.getUpdater(context).requestUpdate(RecordTileService::class.java)
    }

    private const val SCREEN_LOCK_MARGIN_MS = 60_000L
}
