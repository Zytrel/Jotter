package app.jotter.wear

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.core.content.ContextCompat
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Starts a recording for the tile without showing the app: Android only lets a visible activity start the microphone
 * service, so this one is transparent and closes as soon as the recording runs. Only without the microphone permission
 * does the app open, to ask for it.
 */
class TileStartActivity : ComponentActivity() {
    private var handled = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // No animation when it opens or closes: the tile must not seem to change to another screen.
        if (Build.VERSION.SDK_INT >= 34) {
            overrideActivityTransition(OVERRIDE_TRANSITION_OPEN, 0, 0)
            overrideActivityTransition(OVERRIDE_TRANSITION_CLOSE, 0, 0)
        } else {
            @Suppress("DEPRECATION")
            overridePendingTransition(0, 0)
        }
        // A recreated activity must not start recording again.
        if (savedInstanceState != null) finish()
    }

    override fun onResume() {
        super.onResume()
        // Here and not in onCreate: the activity counts as visible now.
        if (handled || isFinishing) return
        handled = true
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            startActivity(
                Intent(this, MainActivity::class.java)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                    .putExtra(MainActivity.EXTRA_RECORD, true),
            )
            finish()
            return
        }
        // The tile is on screen now and stays there, so the recording keeps the screen on for it.
        if (!Recording.state.value.recording) Recording.startingFromTile(true)
        RecorderService.start(this)
        lifecycleScope.launch {
            // Stay until the service has the microphone. A failed start shows on the tile, so give up after a moment.
            withTimeoutOrNull(START_TIMEOUT_MS) { Recording.state.first { it.recording } }
            // A start that never came must not keep the screen on for a later recording from the app.
            if (!Recording.state.value.recording) Recording.startingFromTile(false)
            finish()
        }
    }

    override fun finish() {
        super.finish()
        if (Build.VERSION.SDK_INT < 34) {
            @Suppress("DEPRECATION")
            overridePendingTransition(0, 0)
        }
    }

    private companion object {
        const val START_TIMEOUT_MS = 2_000L
    }
}
