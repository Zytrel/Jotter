package app.jotter

import android.app.Application
import android.content.res.Configuration
import android.os.Build
import android.os.Process
import android.os.SystemClock
import app.jotter.audio.RingerGuard
import app.jotter.widget.Widgets
import kotlin.concurrent.thread

class JotterApplication : Application() {
    override fun onCreate() {
        super.onCreate()
        // A recording that ended in a crash may have left the device muted: no recording runs in a fresh process, so put it back.
        RingerGuard.recover(this)
        Widgets.followRecorder(this)
        val started = System.currentTimeMillis() - (SystemClock.elapsedRealtime() - Process.getStartElapsedRealtime())
        thread(name = "leftovers", priority = Thread.MIN_PRIORITY) { removeLeftovers(started) }
    }

    /**
     * Working files of an earlier process that was ended in the middle of its work: decoded audio takes hundreds of MB, and
     * nobody else removes them. What this process makes is newer than its start and stays.
     */
    private fun removeLeftovers(started: Long) {
        runCatching {
            cacheDir.listFiles { f -> LEFTOVERS.any { f.name.startsWith(it) } && f.lastModified() < started - 1000 }?.forEach { it.deleteRecursively() }
        }
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        // Before Android 12 a widget carries only the colors of the moment it was drawn: draw again when the phone goes dark or light.
        if (Build.VERSION.SDK_INT < 31) Widgets.updateAll(this)
    }

    private companion object {
        /** The beginnings of the names in the cache folder: AudioEditor and MicChannels, LiveRecording, AudioImport, WatchReturn, SafLocalFolder. */
        val LEFTOVERS = listOf("audio-edit-", "recorded", "import", "watch-", "drive-", "transcript-")
    }
}
