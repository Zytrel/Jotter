package app.jotter.audio

import android.content.Context
import android.media.MediaPlayer
import android.net.Uri
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

data class PlayerState(
    val key: String? = null,
    val title: String = "",
    val playing: Boolean = false,
    val positionMs: Int = 0,
    val durationMs: Int = 0,
    val speed: Float = 1f,
)

/** The one player behind the player bar. Call on the main thread. */
class AudioPlayer(private val context: Context, private val scope: CoroutineScope, private val onError: (String) -> Unit) {
    private var player: MediaPlayer? = null
    private var ticker: Job? = null
    private val _state = MutableStateFlow(PlayerState())
    val state = _state.asStateFlow()

    fun load(key: String, title: String, uri: Uri, start: Boolean) {
        release()
        try {
            val next = MediaPlayer()
            player = next
            next.setDataSource(context, uri)
            next.setOnCompletionListener {
                ticker?.cancel()
                _state.update { it.copy(playing = false, positionMs = it.durationMs) }
            }
            next.prepare()
            _state.update { it.copy(key = key, title = title, durationMs = next.duration.coerceAtLeast(0)) }
            if (start) resume()
        } catch (e: Exception) {
            release()
            onError(e.message ?: e.javaClass.simpleName)
        }
    }

    fun toggle() {
        if (_state.value.playing) pause() else resume()
    }

    private fun resume() {
        val p = player ?: return
        p.start()
        // Setting the speed of a paused player would start it, so it is applied only here and while playing.
        applySpeed(p)
        _state.update { it.copy(playing = true) }
        ticker?.cancel()
        ticker = scope.launch {
            while (isActive) {
                _state.update { it.copy(positionMs = p.currentPosition) }
                delay(200)
            }
        }
    }

    fun pause() {
        val p = player ?: return
        ticker?.cancel()
        if (p.isPlaying) p.pause()
        _state.update { it.copy(playing = false, positionMs = p.currentPosition) }
    }

    fun seekTo(ms: Int) {
        val p = player ?: return
        val target = ms.coerceIn(0, _state.value.durationMs)
        p.seekTo(target.toLong(), MediaPlayer.SEEK_CLOSEST)
        _state.update { it.copy(positionMs = target) }
    }

    fun skip(deltaMs: Int) = seekTo(_state.value.positionMs + deltaMs)

    fun cycleSpeed() {
        val next = SPEEDS[(SPEEDS.indexOf(_state.value.speed) + 1) % SPEEDS.size]
        _state.update { it.copy(speed = next) }
        player?.let { if (it.isPlaying) applySpeed(it) }
    }

    private fun applySpeed(p: MediaPlayer) {
        runCatching { p.playbackParams = p.playbackParams.setSpeed(_state.value.speed) }
    }

    fun renamed(oldKey: String, newKey: String, title: String) {
        _state.update { if (it.key == oldKey) it.copy(key = newKey, title = title) else it }
    }

    /** Stops and forgets the loaded note; the chosen speed stays. */
    fun release() {
        ticker?.cancel()
        player?.release()
        player = null
        _state.update { PlayerState(speed = it.speed) }
    }

    private companion object {
        val SPEEDS = listOf(1f, 1.25f, 1.5f, 2f, 0.75f)
    }
}
