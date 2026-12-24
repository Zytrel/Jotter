package app.jotter

import android.content.Intent
import android.graphics.Color
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import app.jotter.ui.JotterTheme
import app.jotter.widget.Widgets

class MainActivity : ComponentActivity() {
    private val vm: MainViewModel by viewModels()

    override fun onStop() {
        app.jotter.data.WearProcessWorker.appOpen--
        vm.onScreen(false)
        // The microphone may have been allowed meanwhile: the widgets then record without opening the app.
        Widgets.updateAll(this)
        super.onStop()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        takeLaunch(intent)
    }

    /** A tap on a home screen widget opened the app: on a note, or to record. Taken once, not again when the app comes back from the recent apps. */
    private fun takeLaunch(intent: Intent?) {
        if (intent == null || intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) return
        val key = intent.getStringExtra(Widgets.EXTRA_NOTE)
        if (key != null) vm.launch.value = Launch.Open(key)
        else if (intent.getBooleanExtra(Widgets.EXTRA_RECORD, false)) vm.launch.value = Launch.Record
        intent.removeExtra(Widgets.EXTRA_NOTE)
        intent.removeExtra(Widgets.EXTRA_RECORD)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // Always dark, so the system bar icons stay light.
        enableEdgeToEdge(SystemBarStyle.dark(Color.TRANSPARENT), SystemBarStyle.dark(Color.TRANSPARENT))
        if (savedInstanceState == null) takeLaunch(intent)
        setContent { JotterTheme { JotterApp(vm) } }
    }

    override fun onStart() {
        super.onStart()
        app.jotter.data.WearProcessWorker.appOpen++
        // While the app is on screen the view model processes; otherwise the background worker does.
        vm.refresh(process = true)
        vm.onScreen(true)   // from here on a look at Drive every 2 minutes
    }
}
