package app.jotter

import android.content.Intent
import android.net.Uri
import androidx.core.content.IntentCompat
import android.graphics.Color
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import android.content.res.Resources
import android.graphics.drawable.ColorDrawable
import android.os.Build
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import app.jotter.core.AppTheme
import app.jotter.ui.JotterTheme
import app.jotter.ui.isDarkTheme
import app.jotter.widget.Widgets

class MainActivity : ComponentActivity() {
    private val vm: MainViewModel by viewModels()

    override fun onStop() {
        AppScreen.stopped()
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

    /** A tap on a home screen widget or a share opened the app: on a note, to record, to choose audio files, or with audio to add. Taken once, not again when the app comes back from the recent apps. */
    private fun takeLaunch(intent: Intent?) {
        if (intent == null || intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) return
        // "Share" in another app, with Jotter as the target.
        if (intent.action == Intent.ACTION_SEND || intent.action == Intent.ACTION_SEND_MULTIPLE) {
            val uris = if (intent.action == Intent.ACTION_SEND) listOfNotNull(IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java))
                else IntentCompat.getParcelableArrayListExtra(intent, Intent.EXTRA_STREAM, Uri::class.java).orEmpty()
            vm.importAudio(uris)
            intent.action = null
            return
        }
        val key = intent.getStringExtra(Widgets.EXTRA_NOTE)
        if (key != null) vm.launch.value = Launch.Open(key)
        else if (intent.getBooleanExtra(Widgets.EXTRA_RECORD, false)) vm.launch.value = Launch.Record
        else if (intent.getBooleanExtra(Widgets.EXTRA_ADD_AUDIO, false)) vm.launch.value = Launch.AddAudio
        intent.removeExtra(Widgets.EXTRA_NOTE)
        intent.removeExtra(Widgets.EXTRA_RECORD)
        intent.removeExtra(Widgets.EXTRA_ADD_AUDIO)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) takeLaunch(intent)
        setContent {
            val state by vm.state.collectAsState()
            val theme = state.settings.theme
            val colors = state.settings.colors
            val dark = isDarkTheme(theme, colors)
            val own = AppTheme.colors(theme, colors)
            val behind = own?.page ?: if (dark) DARK_WINDOW else LIGHT_WINDOW
            // The icons of the system bars are light on dark and dark on light; the window behind the app has the app's color,
            // so nothing else shows through while it is resized or turned.
            DisposableEffect(dark, behind) {
                val bars = if (dark) SystemBarStyle.dark(Color.TRANSPARENT) else SystemBarStyle.light(Color.TRANSPARENT, Color.TRANSPARENT)
                enableEdgeToEdge(bars, bars)
                window.setBackgroundDrawable(ColorDrawable(behind))
                onDispose { }
            }
            // The next start shows its launch screen in the chosen theme (Android 12 and later; Android remembers it). It knows only
            // light and dark, so a theme in colors takes the one that is closer.
            val launch = if (own == null) theme else if (dark) AppTheme.DARK else AppTheme.LIGHT
            LaunchedEffect(launch) {
                if (Build.VERSION.SDK_INT >= 31) {
                    splashScreen.setSplashScreenTheme(
                        when (launch) {
                            AppTheme.LIGHT -> R.style.Theme_Jotter_Launch_Light
                            AppTheme.DARK -> R.style.Theme_Jotter_Launch_Dark
                            else -> Resources.ID_NULL   // follows the system
                        },
                    )
                }
            }
            JotterTheme(theme, state.settings.look, colors) { JotterApp(vm) }
        }
    }

    override fun onStart() {
        super.onStart()
        AppScreen.started()
        // While the app is on screen the view model processes; otherwise the background worker does, except for the
        // work of the phone itself (audio edits, its speech model): that has waited for this moment.
        vm.refresh(process = true)
        vm.onScreen(true)   // from here on a look at Drive every 2 minutes
    }
}

// The backgrounds of the two themes (ui/Theme.kt), for the window behind the app.
private const val DARK_WINDOW = 0xFF1B1D20.toInt()
private const val LIGHT_WINDOW = 0xFFF6F6F7.toInt()
