package app.jotter.wear

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.media.AudioAttributes
import android.media.AudioDeviceInfo
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaPlayer
import android.provider.Settings
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import java.io.File

/**
 * Plays one recording: over Bluetooth when headphones are connected (Android routes it there), otherwise over the watch's
 * speaker. Only while the app is on screen. All calls on the main thread.
 */
class NotePlayer(context: Context, private val file: File) {
    private val context = context.applicationContext
    private val audio = this.context.getSystemService(AudioManager::class.java)
    private var player: MediaPlayer? = null

    var playing by mutableStateOf(false)
        private set
    var positionMs by mutableLongStateOf(0L)
        private set
    var failed by mutableStateOf(false)
        private set

    private val attributes = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_MEDIA)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH)
        .build()
    private val focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT)
        .setAudioAttributes(attributes)
        .setWillPauseWhenDucked(true)
        .setOnAudioFocusChangeListener { change -> if (change < 0) pause() }
        .build()

    /** Headphones were disconnected: do not carry on over the speaker. */
    private val disconnected = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) = pause()
    }

    init {
        ContextCompat.registerReceiver(
            this.context, disconnected, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY), ContextCompat.RECEIVER_NOT_EXPORTED,
        )
    }

    fun toggle() = if (playing) pause() else play()

    private fun play() {
        if (!canBeHeard()) {
            // A watch without a speaker: let the user connect headphones.
            runCatching { context.startActivity(Intent(Settings.ACTION_BLUETOOTH_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
            return
        }
        if (audio.requestAudioFocus(focus) != AudioManager.AUDIOFOCUS_REQUEST_GRANTED) return
        try {
            val p = player ?: open().also { player = it }
            p.start()
            playing = true
            failed = false
        } catch (e: Exception) {
            fail()
        }
    }

    private fun open(): MediaPlayer {
        val p = MediaPlayer()
        try {
            p.setAudioAttributes(attributes)
            p.setDataSource(file.absolutePath)
            p.setOnCompletionListener {
                stopped()
                positionMs = 0L   // the next start begins at the beginning again
            }
            p.setOnErrorListener { _, _, _ -> fail(); true }
            p.prepare()
            return p
        } catch (e: Exception) {
            p.release()
            throw e
        }
    }

    fun pause() {
        if (!playing) return
        runCatching { player?.pause() }
        update()
        stopped()
    }

    /** Reads the position; called regularly while playing. */
    fun update() {
        if (playing) positionMs = runCatching { player?.currentPosition?.toLong() }.getOrNull() ?: positionMs
    }

    fun release() {
        context.unregisterReceiver(disconnected)
        player?.release()
        player = null
        stopped()
    }

    private fun fail() {
        player?.release()
        player = null
        positionMs = 0L
        failed = true
        stopped()
    }

    private fun stopped() {
        playing = false
        audio.abandonAudioFocusRequest(focus)
    }

    private fun canBeHeard(): Boolean =
        context.packageManager.hasSystemFeature(PackageManager.FEATURE_AUDIO_OUTPUT) ||
            audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).any { it.type in BLUETOOTH }

    private companion object {
        val BLUETOOTH = setOf(
            AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
            AudioDeviceInfo.TYPE_BLE_HEADSET,
            AudioDeviceInfo.TYPE_BLE_SPEAKER,
        )
    }
}
