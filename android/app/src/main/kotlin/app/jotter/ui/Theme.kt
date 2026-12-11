package app.jotter.ui

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

// The dark theme of the desktop app (Jotter.App/Themes/Dark.xaml).
private val Bg = Color(0xFF141414)
private val Panel = Color(0xFF1B1B1B)
private val Raised = Color(0xFF242424)
private val Line = Color(0xFF333333)
private val Ink = Color(0xFFF0F0F0)
private val Muted = Color(0xFF8A8A8A)
private val Accent = Color(0xFF4C9BFF)
private val Danger = Color(0xFFFF6B6B)

/** Marks new notes. */
val StatusOn = Color(0xFF3FB950)

@Composable
fun JotterTheme(content: @Composable () -> Unit) {
    val scheme = darkColorScheme(
        primary = Accent,
        onPrimary = Bg,
        primaryContainer = Raised,
        onPrimaryContainer = Ink,
        secondaryContainer = Raised,
        onSecondaryContainer = Ink,
        background = Bg,
        onBackground = Ink,
        surface = Bg,
        onSurface = Ink,
        surfaceVariant = Raised,
        onSurfaceVariant = Muted,
        surfaceContainerLowest = Bg,
        surfaceContainerLow = Panel,
        surfaceContainer = Panel,
        surfaceContainerHigh = Raised,
        surfaceContainerHighest = Raised,
        outline = Muted,
        outlineVariant = Line,
        error = Danger,
        onError = Bg,
    )
    MaterialTheme(colorScheme = scheme, content = content)
}
