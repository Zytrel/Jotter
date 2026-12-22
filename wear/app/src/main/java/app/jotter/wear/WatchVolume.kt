package app.jotter.wear

import android.content.Context
import android.media.AudioDeviceInfo
import android.media.AudioManager
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/** The media volume from [min] to [max], and whether the sound goes to a Bluetooth device instead of the watch's speaker. */
data class VolumeLevel(val level: Int, val min: Int, val max: Int, val bluetooth: Boolean, val fixed: Boolean = false) {
    val fraction: Float get() = if (max > min) ((level - min).toFloat() / (max - min)).coerceIn(0f, 1f) else 0f
    val muted: Boolean get() = level <= 0
    val canLower: Boolean get() = !fixed && level > min
    val canRaise: Boolean get() = !fixed && level < max
}

/** The watch's media volume, which applies to the speaker and to headphones alike (Android keeps a level for each). */
class WatchVolume(context: Context) {
    private val audio = context.applicationContext.getSystemService(AudioManager::class.java)

    var state by mutableStateOf(read())
        private set

    /** Android has no public event for volume changes, so the player asks regularly. */
    fun refresh() {
        state = read()
    }

    fun step(louder: Boolean) {
        val direction = if (louder) AudioManager.ADJUST_RAISE else AudioManager.ADJUST_LOWER
        // No system panel: the player shows the level itself. "Do not disturb" may refuse the change.
        runCatching { audio.adjustStreamVolume(AudioManager.STREAM_MUSIC, direction, 0) }
        refresh()
    }

    private fun read() = VolumeLevel(
        level = audio.getStreamVolume(AudioManager.STREAM_MUSIC),
        min = audio.getStreamMinVolume(AudioManager.STREAM_MUSIC),
        max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC),
        bluetooth = audio.hasBluetoothOutput(),
        fixed = audio.isVolumeFixed,
    )
}

private val BLUETOOTH = setOf(
    AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
    AudioDeviceInfo.TYPE_BLE_HEADSET,
    AudioDeviceInfo.TYPE_BLE_SPEAKER,
)

internal fun AudioManager.hasBluetoothOutput(): Boolean =
    getDevices(AudioManager.GET_DEVICES_OUTPUTS).any { it.type in BLUETOOTH }
