package app.jotter

import android.app.Application
import app.jotter.audio.RingerGuard

class JotterApplication : Application() {
    override fun onCreate() {
        super.onCreate()
        // A recording that ended in a crash may have left the device muted: no recording runs in a fresh process, so put it back.
        RingerGuard.recover(this)
    }
}
