package app.jotter.ui

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.ui.unit.dp
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.runtime.getValue
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.lerp
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import app.jotter.R
import app.jotter.core.AppLook
import app.jotter.core.AppTheme

/** The colors one theme is made of; the names are those of the desktop app (Jotter.App/Themes/Dark.xaml and Light.xaml). */
private data class Palette(
    val bg: Color, val panel: Color, val raised: Color, val tonal: Color, val line: Color, val ink: Color, val muted: Color,
    val danger: Color, val gold: Color, val accent: Color, val onAccent: Color, val wave: Color, val waveLoud: Color,
    val goldQuiet: Color, val selected: Color,
) {
    /** The colors on the way from this theme ([t] = 0) to [other] ([t] = 1). */
    fun towards(other: Palette, t: Float) = if (t <= 0f) this else if (t >= 1f) other else Palette(
        lerp(bg, other.bg, t), lerp(panel, other.panel, t), lerp(raised, other.raised, t), lerp(tonal, other.tonal, t),
        lerp(line, other.line, t), lerp(ink, other.ink, t), lerp(muted, other.muted, t), lerp(danger, other.danger, t),
        lerp(gold, other.gold, t), lerp(accent, other.accent, t), lerp(onAccent, other.onAccent, t), lerp(wave, other.wave, t),
        lerp(waveLoud, other.waveLoud, t), lerp(goldQuiet, other.goldQuiet, t), lerp(selected, other.selected, t),
    )
}

// Graphite with the gold of the feather icon.
private val Dark = Palette(
    bg = Color(0xFF1B1D20), panel = Color(0xFF222427), raised = Color(0xFF2B2E32), tonal = Color(0xFF2B2E32),
    line = Color(0xFF35383D), ink = Color(0xFFECEAE4), muted = Color(0xFFA3A6AC), danger = Color(0xFFFF8A80),
    gold = Color(0xFFE0B050), accent = Color(0xFFE0B050), onAccent = Color(0xFF1B1D20), wave = Color(0xFF4A4E55),
    waveLoud = Color(0xFF8F836B), goldQuiet = Color(0xFFA47C34), selected = Color(0xFF332D1F),
)

// The light theme of the desktop app. Gold is too pale to read as text on it: words and thin lines take the darker accent.
private val Light = Palette(
    bg = Color(0xFFF6F6F7), panel = Color(0xFFECEDEF), raised = Color(0xFFFFFFFF), tonal = Color(0xFFE1E3E6),
    line = Color(0xFFD3D5D9), ink = Color(0xFF1F2124), muted = Color(0xFF5A5D64), danger = Color(0xFFB3261E),
    gold = Color(0xFFC8932B), accent = Color(0xFF7A5406), onAccent = Color(0xFFFFFFFF), wave = Color(0xFFB4B7BD),
    waveLoud = Color(0xFF8C8372), goldQuiet = Color(0xFFE2C386), selected = Color(0xFFF1E4C3),
)

/** The colors on screen right now: [JotterTheme] provides them, and moves them step by step while the theme changes. */
private val LocalPalette = staticCompositionLocalOf { Dark }

/** The one accent: primary controls (record, play, switches), marks (new notes, stars) and the played part of a waveform. */
val Gold: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.gold

/** The accent for words and thin lines: the gold itself in dark, a darker tone in light, where gold is too pale to read. */
val GoldText: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.accent

/** The quiet part of a level meter or seek bar. */
val Wave: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.wave

/** The loudest bars of a waveform that were not played yet; quieter ones fade towards [Wave]. */
val WaveLoud: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.waveLoud

/** The quietest played bars of a waveform; louder ones brighten towards [Gold]. */
val GoldQuiet: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.goldQuiet

/** Behind the note that is open, in the list beside it (tablet), and behind the chosen settings category. */
val SelectedRow: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.selected

private val LocalModernLook = staticCompositionLocalOf { false }

/** Whether the "Style" setting is the modern look ([AppLook.MODERN]) and not the classic one. */
val ModernLook: Boolean @Composable @ReadOnlyComposable get() = LocalModernLook.current

/** Whether [theme] (the "Theme" setting, see [AppTheme]) means the dark look right now. */
@Composable
fun isDarkTheme(theme: String) = AppTheme.isDark(theme, isSystemInDarkTheme())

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

/**
 * Jotter's look. [theme] is the "Theme" setting; a change (in the settings, or of the system's own theme) fades from one set
 * of colors to the other instead of jumping. [look] is the "Style" setting; the colors are the same in both.
 */
@Composable
fun JotterTheme(theme: String = AppTheme.DARK, look: String = AppLook.CLASSIC, content: @Composable () -> Unit) {
    val dark = isDarkTheme(theme)
    // 0 = dark, 1 = light. The first picture is in the right theme at once.
    val light by animateFloatAsState(if (dark) 0f else 1f, tween(THEME_FADE_MS), label = "theme")
    val p = Dark.towards(Light, light)
    val scheme = (if (light < 0.5f) darkColorScheme() else lightColorScheme()).copy(
        primary = p.accent,
        onPrimary = p.onAccent,
        primaryContainer = p.tonal,
        onPrimaryContainer = p.ink,
        secondary = p.accent,
        onSecondary = p.onAccent,
        secondaryContainer = p.tonal,
        onSecondaryContainer = p.ink,
        tertiary = p.accent,
        onTertiary = p.onAccent,
        tertiaryContainer = p.tonal,
        onTertiaryContainer = p.ink,
        background = p.bg,
        onBackground = p.ink,
        surface = p.bg,
        onSurface = p.ink,
        surfaceVariant = p.tonal,
        onSurfaceVariant = p.muted,
        surfaceContainerLowest = p.bg,
        surfaceContainerLow = p.panel,
        surfaceContainer = p.panel,
        surfaceContainerHigh = p.raised,
        surfaceContainerHighest = p.raised,
        outline = p.muted,
        outlineVariant = p.line,
        error = p.danger,
        onError = p.bg,
        // The message bar at the bottom: the other theme's page and ink, its action in gold.
        inverseSurface = p.ink,
        inverseOnSurface = p.bg,
        inversePrimary = if (light < 0.5f) Light.accent else Dark.accent,
    )
    // Menus and text fields get the rounder corners of the desktop app.
    val shapes = Shapes(extraSmall = RoundedCornerShape(10.dp))
    CompositionLocalProvider(LocalPalette provides p, LocalModernLook provides (look == AppLook.MODERN)) {
        MaterialTheme(colorScheme = scheme, typography = Type, shapes = shapes, content = content)
    }
}

private const val THEME_FADE_MS = 260
