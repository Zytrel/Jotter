package app.jotter.audio

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaPlayer
import android.net.Uri
import android.os.SystemClock
import android.util.Log
import app.jotter.core.AudioWork
import app.jotter.core.PeakStore
import app.jotter.core.SilenceSkip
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
    /** The silence that can be left out ([SilenceSkip]); empty until decoded. */
    val skips: List<IntRange> = emptyList(),
)

/** The one player behind the player bar. Call on the main thread. */
class AudioPlayer(
    private val context: Context,
    private val scope: CoroutineScope,
    /** Whether to ask other apps to pause while a recording plays. */
    private val takeFocus: () -> Boolean = { false },
    /** Whether to leave out the silence of a recording. The file is not changed. */
    private val skipSilence: () -> Boolean = { false },
    /** Where the waveforms are remembered, so a recording is decoded for its outline once and not at every opening. */
    private val peakStore: PeakStore? = null,
    /** Where the audio of the note with this key is now, null when it is gone: for opening it again (see [reopen]). */
    private val find: (String) -> Uri? = { null },
    private val onError: (String) -> Unit,
) {
    private var focus: AudioFocusRequest? = null
    private var player: MediaPlayer? = null
    private var ticker: Job? = null
    private var peaksJob: Job? = null
    private val _state = MutableStateFlow(PlayerState())
    val state = _state.asStateFlow()

    /** The version of the audio that is loaded, as given to [load]. */
    var stamp: AudioWork.Revision? = null
        private set

    /** [stamp] says which audio this is ([AudioWork.Revision]); the waveform is only remembered when the folder tells enough about it. */
    fun load(key: String, title: String, uri: Uri, start: Boolean, stamp: AudioWork.Revision) {
        release()
        try {
            this.stamp = stamp
            val next = open(uri)
            _state.update { it.copy(key = key, title = title, durationMs = next.duration.coerceAtLeast(0)) }
            if (start) resume()
            peaksJob = scope.launch {
                val outline = withContext(Dispatchers.Default) {
                    val recording = stamp.cacheVersion?.let { version ->
                        runCatching { context.contentResolver.openInputStream(uri)?.let { AudioWork.recording(version, it) } }.getOrNull()
                    }
                    recording?.let { peakStore?.read(it, PEAK_SLICES) }
                        ?: Peaks.of(context, uri, PEAK_SLICES)?.also { measured -> if (recording != null) peakStore?.write(recording, measured) }
                }
                _state.update { it.copy(peaks = outline?.peaks, skips = outline?.skips ?: emptyList()) }   // another recording would have ended this job; this one may have a new name by now
            }
        } catch (e: Exception) {
            release()
            onError(e.message ?: e.javaClass.simpleName)
        }
    }

    private fun open(uri: Uri): MediaPlayer {
        val next = MediaPlayer()
        player = next
        next.setDataSource(context, uri)
        next.setOnCompletionListener {
            ticker?.cancel()
            abandonFocus()
            _state.update { it.copy(playing = false, positionMs = it.durationMs) }
        }
        // The media service died, or the file was written anew under the player: this player is of no use any more. The note
        // stays loaded where it is, and the next tap on play opens it again.
        next.setOnErrorListener { _, what, extra ->
            Log.w(TAG, "The player stopped with error $what, $extra")
            if (player === next) letGo()
            true
        }
        next.setOnSeekCompleteListener { if (player === next) seeking = null }
        next.prepare()
        return next
    }

    /** Without a player, but still showing the note. */
    private fun letGo() {
        ticker?.cancel()
        abandonFocus()
        player?.release()
        player = null
        seeking = null
        _state.update { it.copy(playing = false) }
    }

    /** A new player for the note that is shown, at the place where the last one stopped. */
    private fun reopen(): MediaPlayer? {
        val now = _state.value
        val key = now.key ?: return null
        letGo()
        try {
            val next = open(find(key) ?: error("The recording is gone"))
            _state.update { it.copy(durationMs = next.duration.coerceAtLeast(0)) }
            if (now.positionMs < now.durationMs) seekTo(now.positionMs)   // at the end: from the start, as ever
            return next
        } catch (e: Exception) {
            letGo()
            onError(e.message ?: e.javaClass.simpleName)
            return null
        }
    }

    /** The audio of the loaded note was written anew (processed, or another version from Drive): goes on with that. */
    fun replaced(uri: Uri, stamp: AudioWork.Revision) {
        val now = _state.value
        val key = now.key ?: return
        load(key, now.title, uri, start = false, stamp = stamp)
        if (_state.value.key == null) return
        if (now.positionMs < now.durationMs) seekTo(now.positionMs)
        if (now.playing) resume()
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
        var p = player ?: reopen() ?: return
        _state.value.let { now -> SilenceSkip.from(now.positionMs, silence()).let { if (it != now.positionMs) seekTo(it) } }   // paused in a silence, or at the start of one
        requestFocus()
        // A player that ran into an error refuses to start by throwing: once more with a new one.
        try { p.start() } catch (_: IllegalStateException) {
            p = reopen() ?: return
            requestFocus()
            try { p.start() } catch (e: IllegalStateException) {
                letGo()
                onError(e.message ?: e.javaClass.simpleName)
                return
            }
        }
        // Setting the speed of a paused player would start it, so it is applied only here and while playing.
        applySpeed(p)
        _state.update { it.copy(playing = true) }
        ticker?.cancel()
        ticker = scope.launch {
            while (isActive) {
                var now = runCatching { p.currentPosition }.getOrNull() ?: break   // a player in its error state
                val skips = silence()
                now = pendingSeek() ?: SilenceSkip.from(now, skips).also { if (it - now > SEEK_PLAY_MS) seek(p, it) }
                _state.update { it.copy(positionMs = now) }
                // Looks again when the next silence begins, so that little of it is heard.
                val ahead = skips.firstOrNull { it.first > now }?.let { (it.first - now) / _state.value.speed } ?: TICK_MS.toFloat()
                delay(ahead.toLong().coerceIn(20, TICK_MS))
            }
        }
    }

    fun pause() {
        val p = player ?: return
        ticker?.cancel()
        abandonFocus()
        val now = runCatching { if (p.isPlaying) p.pause(); p.currentPosition }.getOrNull()   // null: a player in its error state
        _state.update { it.copy(playing = false, positionMs = pendingSeek() ?: now ?: it.positionMs) }
    }

    fun seekTo(ms: Int) {
        val p = player
        var target = ms.coerceIn(0, _state.value.durationMs)
        if (_state.value.playing) target = SilenceSkip.from(target, silence())
        if (p != null && !seek(p, target)) return
        _state.update { it.copy(positionMs = target) }
    }

    /** Where the player was sent last, until it is there, and when to stop waiting for that: until then it may still tell the old place. */
    private var seeking: Int? = null
    private var seekingUntil = 0L

    private fun pendingSeek() = seeking?.takeIf { SystemClock.elapsedRealtime() < seekingUntil }

    /** False for a player in its error state. */
    private fun seek(p: MediaPlayer, target: Int): Boolean {
        try { p.seekTo(target.toLong(), MediaPlayer.SEEK_CLOSEST) } catch (e: IllegalStateException) { return false }
        seeking = target
        seekingUntil = SystemClock.elapsedRealtime() + SEEK_WAIT_MS
        return true
    }

    /** What to leave out of the loaded recording right now. */
    private fun silence() = if (skipSilence()) _state.value.skips else emptyList()

    /** By so much listening time: silence that is left out does not count. */
    fun skip(deltaMs: Int) = seekTo(SilenceSkip.move(_state.value.positionMs, deltaMs, silence()))

    fun setSpeed(next: Float) {
        _state.update { it.copy(speed = next) }
        player?.let { if (_state.value.playing) applySpeed(it) }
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
        seeking = null
        stamp = null
        _state.update { PlayerState(speed = it.speed) }
    }

    companion object {
        val SPEEDS = listOf(0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f)
        private const val PEAK_SLICES = 400
        private const val TICK_MS = 200L
        private const val SEEK_WAIT_MS = 1000L
        /** A seek may end a little before its target: that is no reason for another one. */
        private const val SEEK_PLAY_MS = 150
        private const val TAG = "JotterPlayer"
    }
}
