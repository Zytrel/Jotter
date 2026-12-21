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
        app.jotter.data.WearProcessWorker.appOpen++
        // While the app is on screen the view model processes; otherwise the background worker does.
        vm.refresh(process = true)
    }
}
