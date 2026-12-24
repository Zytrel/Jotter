package app.jotter

import android.app.Application
import android.content.res.Configuration
import android.os.Build
import app.jotter.audio.RingerGuard
import app.jotter.widget.Widgets

class JotterApplication : Application() {
    override fun onCreate() {
        super.onCreate()
        // A recording that ended in a crash may have left the device muted: no recording runs in a fresh process, so put it back.
        RingerGuard.recover(this)
        Widgets.followRecorder(this)
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        // Before Android 12 a widget carries only the colors of the moment it was drawn: draw again when the phone goes dark or light.
        if (Build.VERSION.SDK_INT < 31) Widgets.updateAll(this)
    }
}
