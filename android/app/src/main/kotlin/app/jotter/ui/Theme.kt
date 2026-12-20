package app.jotter.ui

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.ui.unit.dp
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import app.jotter.R

// The dark theme of the desktop app (Jotter.App/Themes/Dark.xaml): graphite with the gold of the feather icon.
private val Bg = Color(0xFF1B1D20)
private val Panel = Color(0xFF222427)
private val Raised = Color(0xFF2B2E32)
private val Line = Color(0xFF35383D)
private val Ink = Color(0xFFECEAE4)
private val Muted = Color(0xFFA3A6AC)
private val Danger = Color(0xFFFF8A80)

/** The one accent: primary controls (record, play, switches) and the mark of new notes. */
val Gold = Color(0xFFE0B050)

/** The quiet part of a level meter or seek bar. */
val Wave = Color(0xFF4A4E55)

/** The loudest bars of a waveform that were not played yet; quieter ones fade towards [Wave]. */
val WaveLoud = Color(0xFF8F836B)

/** The quietest played bars of a waveform; louder ones brighten towards [Gold]. */
val GoldQuiet = Color(0xFFA47C34)

/** Marks what worked (a transcribed recording). */
val StatusOn = Color(0xFF5CCB7A)

/** Newsreader, the typeface of titles and transcripts (SIL Open Font License, see THIRD-PARTY-NOTICES.md). */
val Serif = FontFamily(Font(R.font.newsreader_text, FontWeight.Normal))
val SerifDisplay = FontFamily(Font(R.font.newsreader_display, FontWeight.Medium))

private val Type = Typography().let {
    it.copy(
        displayMedium = it.displayMedium.copy(fontFamily = SerifDisplay, fontWeight = FontWeight.Medium),
        headlineMedium = it.headlineMedium.copy(fontFamily = SerifDisplay, fontWeight = FontWeight.Medium),
        headlineSmall = it.headlineSmall.copy(fontFamily = SerifDisplay, fontWeight = FontWeight.Medium),
        titleLarge = it.titleLarge.copy(fontFamily = SerifDisplay, fontWeight = FontWeight.Medium),
    )
}

@Composable
fun JotterTheme(content: @Composable () -> Unit) {
    val scheme = darkColorScheme(
        primary = Gold,
        onPrimary = Bg,
        primaryContainer = Raised,
        onPrimaryContainer = Ink,
        secondary = Gold,
        onSecondary = Bg,
        secondaryContainer = Raised,
        onSecondaryContainer = Ink,
        tertiary = Gold,
        onTertiary = Bg,
        tertiaryContainer = Raised,
        onTertiaryContainer = Ink,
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
    // Menus and text fields get the rounder corners of the desktop app.
    val shapes = Shapes(extraSmall = RoundedCornerShape(10.dp))
    MaterialTheme(colorScheme = scheme, typography = Type, shapes = shapes, content = content)
}
