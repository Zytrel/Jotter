package app.jotter

import android.graphics.Color
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import app.jotter.ui.JotterTheme

class MainActivity : ComponentActivity() {
    private val vm: MainViewModel by viewModels()

    override fun onStart() {
        super.onStart()
        app.jotter.data.WearProcessWorker.appOpen++
    }

    override fun onStop() {
        app.jotter.data.WearProcessWorker.appOpen--
        super.onStop()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // Always dark, so the system bar icons stay light.
        enableEdgeToEdge(SystemBarStyle.dark(Color.TRANSPARENT), SystemBarStyle.dark(Color.TRANSPARENT))
        setContent { JotterTheme { JotterApp(vm) } }
    }

    override fun onStart() {
        super.onStart()
        // Processing only runs while the app is open, like the desktop app.
        vm.refresh(process = true)
    }
}
