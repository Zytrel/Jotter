package app.jotter.audio

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaPlayer
import android.net.Uri
import app.jotter.core.PeakStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class PlayerState(
    val key: String? = null,
    val title: String = "",
    val playing: Boolean = false,
    val positionMs: Int = 0,
    val durationMs: Int = 0,
    val speed: Float = 1f,
    /** Loudness outline for the waveform, null until decoded. */
    val peaks: FloatArray? = null,
)

/** The one player behind the player bar. Call on the main thread. */
class AudioPlayer(
    private val context: Context,
    private val scope: CoroutineScope,
    /** Whether to ask other apps to pause while a recording plays. */
    private val takeFocus: () -> Boolean = { false },
    /** Where the waveforms are remembered, so a recording is decoded for its outline once and not at every opening. */
    private val peakStore: PeakStore? = null,
    private val onError: (String) -> Unit,
) {
    private var focus: AudioFocusRequest? = null
    private var player: MediaPlayer? = null
    private var ticker: Job? = null
    private var peaksJob: Job? = null
    private val _state = MutableStateFlow(PlayerState())
    val state = _state.asStateFlow()

    /** [stamp] tells one version of the audio from another (see [PeakStore]); null: the waveform is not remembered. */
    fun load(key: String, title: String, uri: Uri, start: Boolean, stamp: String? = null) {
        release()
        try {
            val next = MediaPlayer()
            player = next
            next.setDataSource(context, uri)
            next.setOnCompletionListener {
                ticker?.cancel()
                abandonFocus()
                _state.update { it.copy(playing = false, positionMs = it.durationMs) }
            }
            next.prepare()
            _state.update { it.copy(key = key, title = title, durationMs = next.duration.coerceAtLeast(0)) }
            if (start) resume()
            peaksJob = scope.launch {
                val peaks = withContext(Dispatchers.Default) {
                    stamp?.let { peakStore?.read(it, PEAK_SLICES) }
                        ?: Peaks.of(context, uri, PEAK_SLICES)?.also { measured -> if (stamp != null) peakStore?.write(stamp, measured) }
                }
                _state.update { if (it.key == key) it.copy(peaks = peaks) else it }
            }
        } catch (e: Exception) {
            release()
            onError(e.message ?: e.javaClass.simpleName)
        }
    }

    fun toggle() {
        if (_state.value.playing) pause() else resume()
    }

    private fun requestFocus() {
        if (focus != null || !takeFocus()) return
        val request = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
            .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build())
            // Another app (or a call) took the audio: stop instead of talking over it.
            .setOnAudioFocusChangeListener { change -> if (change == AudioManager.AUDIOFOCUS_LOSS || change == AudioManager.AUDIOFOCUS_LOSS_TRANSIENT) pause() }
            .build()
        focus = request
        context.getSystemService(AudioManager::class.java).requestAudioFocus(request)
    }

    private fun abandonFocus() {
        val request = focus ?: return
        focus = null
        context.getSystemService(AudioManager::class.java).abandonAudioFocusRequest(request)
    }

    private fun resume() {
        val p = player ?: return
        requestFocus()
        // A player that ran into an error (the media service died, the file became unreadable) refuses to start by throwing.
        try { p.start() } catch (e: IllegalStateException) {
            release()
            onError(e.message ?: e.javaClass.simpleName)
            return
        }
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
        abandonFocus()
        if (p.isPlaying) p.pause()
        _state.update { it.copy(playing = false, positionMs = p.currentPosition) }
    }

    fun seekTo(ms: Int) {
        val p = player ?: return
        val target = ms.coerceIn(0, _state.value.durationMs)
        try { p.seekTo(target.toLong(), MediaPlayer.SEEK_CLOSEST) } catch (e: IllegalStateException) { return }   // a player in its error state
        _state.update { it.copy(positionMs = target) }
    }

    fun skip(deltaMs: Int) = seekTo(_state.value.positionMs + deltaMs)

    fun setSpeed(next: Float) {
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
        peaksJob?.cancel()
        abandonFocus()
        player?.release()
        player = null
        _state.update { PlayerState(speed = it.speed) }
    }

    companion object {
        val SPEEDS = listOf(0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f)
        private const val PEAK_SLICES = 400
    }
}
