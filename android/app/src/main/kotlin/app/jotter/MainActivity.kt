package app.jotter

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

class MainActivity : ComponentActivity() {
    private val vm: MainViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent { JotterTheme { JotterApp(vm) } }
    }

    override fun onStart() {
        super.onStart()
        // Processing only runs while the app is open, like the desktop app.
        vm.refresh(process = true)
    }
}

@Composable
fun JotterTheme(content: @Composable () -> Unit) {
    val green = Color(0xFF2E7D32)
    val scheme = if (isSystemInDarkTheme()) darkColorScheme(primary = Color(0xFF81C784)) else lightColorScheme(primary = green)
    MaterialTheme(colorScheme = scheme, content = content)
}
