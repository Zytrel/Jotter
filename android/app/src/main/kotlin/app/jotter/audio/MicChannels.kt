package app.jotter.audio

import android.content.Context
import android.media.AudioManager
import android.os.Build
import android.util.Log
import app.jotter.core.AudioEditFilter
import app.jotter.core.StereoCheck
import app.jotter.core.StereoSound
import app.jotter.data.MicPreset
import java.io.File

/**
 * Recordings are made in stereo when the microphone delivers it. Android does not say so beforehand: a phone with one
 * microphone takes the order for two channels and fills both with the same sound, or only one. So each stereo recording is
 * looked at when it ends, and what was found is remembered for these microphones and this preset. The same goes for
 * microphones with which a recording in stereo does not even start.
 */
class MicChannels(private val context: Context) {
    private val prefs = context.getSharedPreferences("jotter_microphones", Context.MODE_PRIVATE)

    /** The microphones that are there now, with the preset; a system update may change what they deliver. */
    fun setup(preset: MicPreset): String {
        val devices = context.getSystemService(AudioManager::class.java).getDevices(AudioManager.GET_DEVICES_INPUTS)
            .map { "${it.type}:${it.productName}" }.distinct().sorted()
        return (listOf(preset.id, Build.DISPLAY) + devices).joinToString("|")
    }

    fun wanted(setup: String): Int = if (setup in prefs.getStringSet(MONO, emptySet())!!) 1 else 2

    /**
     * A recording in stereo could not start with this [setup], and one in mono then did. The second time in a row, the next
     * ones start in mono right away; a single time can be a microphone that was busy for a moment.
     */
    fun stereoFailed(setup: String) {
        val once = prefs.getStringSet(FAILED_ONCE, emptySet())!!
        if (setup !in once) {
            prefs.edit().putStringSet(FAILED_ONCE, bounded(once) + setup).apply()
            return
        }
        prefs.edit().putStringSet(FAILED_ONCE, once - setup).putStringSet(MONO, bounded(prefs.getStringSet(MONO, emptySet())!!) + setup).apply()
        Log.i(TAG, "Stereo did not start twice in a row: recording in mono from now on")
    }

    /** A recording in stereo started with this [setup]: an earlier failure was a single one. */
    fun stereoStarted(setup: String) {
        val once = prefs.getStringSet(FAILED_ONCE, emptySet())!!
        if (setup in once) prefs.edit().putStringSet(FAILED_ONCE, once - setup).apply()
    }

    /** Setups of microphones that are gone (a headset, a system before its update) do not pile up. */
    private fun bounded(known: Set<String>): Set<String> = if (known.size > 50) emptySet() else known

    /**
     * Looks at a finished stereo recording. When it is really mono, the next one with this [setup] is made in mono; when only
     * one side has the sound, [recording] itself is replaced by a mono version. Whatever fails here leaves it as it is.
     * Blocks: use a background thread.
     */
    fun check(recording: File, setup: String) {
        try {
            val sample = AudioCodec.sampleChannels(recording) ?: return
            if (sample.silent || sample.result == StereoSound.Stereo) return
            prefs.edit().putStringSet(MONO, bounded(prefs.getStringSet(MONO, emptySet())!!) + setup).apply()
            Log.i(TAG, "The microphone delivers one channel (${sample.result}): recording in mono from now on")
            if (sample.harmful) toMono(recording)
        } catch (e: Exception) {
            Log.w(TAG, "Cannot check the channels of the recording: ${e.message}")
        }
    }

    private fun toMono(recording: File) {
        val dir = File(context.cacheDir, "audio-edit-mono-" + System.nanoTime()).apply { mkdirs() }
        try {
            val pcm = AudioCodec.decode(recording, File(dir, "audio.pcm"))
            // The sample was only a few moments: the whole recording has to agree.
            val whole = StereoCheck()
            val buffer = ShortArray(32768)
            pcm.open().use { while (true) { val n = it.read(buffer); if (n <= 0) break; whole.add(buffer, n) } }
            if (pcm.channels != 2 || !whole.harmful) return
            val mono = File(dir, "mono.m4a")
            AudioCodec.encodeM4a(pcm.only(whole.result), AudioEditFilter(1, pcm.sampleRate, null, 1.0, null), mono)
            val before = AudioCodec.durationUs(recording)
            check(AudioCodec.durationUs(mono) > before - 500_000) { "The mono version is too short" }
            check(mono.renameTo(recording)) { "Cannot replace the recording" }   // both in the app's own storage: one step
        } finally {
            dir.deleteRecursively()
        }
    }

    private companion object {
        const val MONO = "mono"
        const val FAILED_ONCE = "stereoFailedOnce"
        const val TAG = "JotterRecorder"
    }
}
