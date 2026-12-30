package app.jotter.ui

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.ui.unit.dp
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.lerp
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import app.jotter.R
import app.jotter.core.AppColors
import app.jotter.core.AppLook
import app.jotter.core.AppTheme
import app.jotter.core.ColorShades
import app.jotter.core.PageColors
import app.jotter.core.SideColors

/** One color of the app in the shades a theme needs; what each is for: [ColorShades]. */
private data class Tint(
    /** The round button: its gradient from top to bottom, the light rim at its top, and its sign. */
    val high: Color, val disc: Color, val low: Color, val rim: Color, val onDisc: Color,
    val fill: Color, val onFill: Color, val mark: Color, val onMark: Color, val text: Color, val onText: Color,
    val quiet: Color, val loud: Color, val selected: Color,
) {
    fun towards(other: Tint, t: Float) = Tint(
        lerp(high, other.high, t), lerp(disc, other.disc, t), lerp(low, other.low, t), lerp(rim, other.rim, t), lerp(onDisc, other.onDisc, t),
        lerp(fill, other.fill, t), lerp(onFill, other.onFill, t), lerp(mark, other.mark, t), lerp(onMark, other.onMark, t),
        lerp(text, other.text, t), lerp(onText, other.onText, t),
        lerp(quiet, other.quiet, t), lerp(loud, other.loud, t), lerp(selected, other.selected, t),
    )
}

/** The small round buttons beside the big one ([SideButton]): a disc from top to bottom, its sign, its shadow, and how strong its rim is. */
internal data class SideDisc(val high: Color, val low: Color, val sign: Color, val shadow: Color, val rim: Float) {
    fun towards(other: SideDisc, t: Float) =
        SideDisc(lerp(high, other.high, t), lerp(low, other.low, t), lerp(sign, other.sign, t), lerp(shadow, other.shadow, t), rim + (other.rim - rim) * t)
}

/**
 * The colors one theme is made of; the names are those of the desktop app (Jotter.App/Themes/Dark.xaml and Light.xaml).
 * [primary] is for what is tapped, [secondary] for what only shows something: both are gold in the light and the dark theme.
 */
private data class Palette(
    val bg: Color, val panel: Color, val raised: Color, val tonal: Color, val line: Color, val ink: Color, val muted: Color,
    val danger: Color, val wave: Color, val side: SideDisc, val primary: Tint, val secondary: Tint = primary,
) {
    /** The colors on the way from this theme ([t] = 0) to [other] ([t] = 1). */
    fun towards(other: Palette, t: Float) = if (t <= 0f) this else if (t >= 1f) other else Palette(
        lerp(bg, other.bg, t), lerp(panel, other.panel, t), lerp(raised, other.raised, t), lerp(tonal, other.tonal, t),
        lerp(line, other.line, t), lerp(ink, other.ink, t), lerp(muted, other.muted, t), lerp(danger, other.danger, t),
        lerp(wave, other.wave, t), side.towards(other.side, t), primary.towards(other.primary, t), secondary.towards(other.secondary, t),
    )

    fun tint(color: Int): Tint {
        val s = ColorShades.of(color, bg.toArgb(), panel.toArgb(), raised.toArgb(), wave.toArgb())
        return Tint(
            high = Color(s.high), disc = Color(s.fill), low = Color(s.low), rim = Color.White, onDisc = Color(s.onFill),
            fill = Color(s.fill), onFill = Color(s.onFill), mark = Color(s.mark), onMark = Color(s.onMark), text = Color(s.text), onText = Color(s.onText),
            quiet = Color(s.quiet), loud = Color(s.loud), selected = Color(s.selected),
        )
    }
}

// The gold of the feather icon, on graphite.
private val DarkGold = Tint(
    high = Color(0xFFF0CB7A), disc = Color(0xFFE0B050), low = Color(0xFFC4903A), rim = Color(0xFFFFF0C8), onDisc = Color(0xFF1B1D20),
    fill = Color(0xFFE0B050), onFill = Color(0xFF231A05), mark = Color(0xFFE0B050), onMark = Color(0xFF1B1D20), text = Color(0xFFE0B050), onText = Color(0xFF1B1D20),
    quiet = Color(0xFFA47C34), loud = Color(0xFF8F836B), selected = Color(0xFF332D1F),
)

// In the light theme gold is too pale to read as text: words and thin lines take a darker tone. The round button is the same.
private val LightGold = DarkGold.copy(
    fill = Color(0xFFC8932B), mark = Color(0xFFC8932B), onMark = Color.White, text = Color(0xFF7A5406), onText = Color.White,
    quiet = Color(0xFFE2C386), loud = Color(0xFF8C8372), selected = Color(0xFFF1E4C3),
)

// The disc of the watch, and the same shape on a light page.
private val DarkSide = SideDisc(high = Color(0xFF3A3D43), low = Color(0xFF24272B), sign = Color(0xFFE0B050), shadow = Color(0x8C000000), rim = 0.42f)
private val LightSide = SideDisc(high = Color(0xFFFFFFFF), low = Color(0xFFE4E5E8), sign = Color(0xFF7A5406), shadow = Color(0x38000000), rim = 0.6f)

private val Dark = Palette(
    bg = Color(0xFF1B1D20), panel = Color(0xFF222427), raised = Color(0xFF2B2E32), tonal = Color(0xFF2B2E32),
    line = Color(0xFF35383D), ink = Color(0xFFECEAE4), muted = Color(0xFFA3A6AC), danger = Color(0xFFFF8A80),
    wave = Color(0xFF4A4E55), side = DarkSide, primary = DarkGold,
)

private val Light = Palette(
    bg = Color(0xFFF6F6F7), panel = Color(0xFFECEDEF), raised = Color(0xFFFFFFFF), tonal = Color(0xFFE1E3E6),
    line = Color(0xFFD3D5D9), ink = Color(0xFF1F2124), muted = Color(0xFF5A5D64), danger = Color(0xFFB3261E),
    wave = Color(0xFFB4B7BD), side = LightSide, primary = LightGold,
)

/** The theme "Custom". With the background and the gold of one of the two themes it looks just like that theme. */
private fun custom(colors: AppColors): Palette {
    val page = Color(colors.page)
    val ready = listOf(Dark, Light).firstOrNull { it.bg == page }
    val base = ready ?: PageColors.of(colors.page).run {
        Dark.copy(
            bg = page, panel = Color(panel), raised = Color(raised), tonal = Color(tonal), line = Color(line),
            ink = Color(ink), muted = Color(muted), danger = Color(danger), wave = Color(wave),
        )
    }
    fun tint(color: Int) = if (ready != null && color == AppColors.GOLD) ready.primary else base.tint(color)
    val primary = tint(colors.primary)
    val side = if (ready != null && colors.primary == AppColors.GOLD) ready.side else SideColors.of(colors.page, primary.text.toArgb()).run {
        (if (PageColors.isDark(colors.page)) DarkSide else LightSide).copy(high = Color(high), low = Color(low), sign = Color(sign))
    }
    return base.copy(side = side, primary = primary, secondary = tint(colors.secondary))
}

/** The colors on screen right now: [JotterTheme] provides them, and moves them step by step while the theme changes. */
private val LocalPalette = staticCompositionLocalOf { Dark }

/** What is tapped: switches, the rim of an active filter or of a button. */
val Primary: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.mark

/** What is tapped, as words or thin signs: strong enough to read. */
val PrimaryText: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.text

/** What is tapped, as an area: the wide record button, a chosen chip; [OnPrimaryFill] is for what is written on it. */
val PrimaryFill: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.fill
val OnPrimaryFill: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.onFill

/** The round button ([BigButton]): the gradient from top to bottom, its light rim, and the sign on it. */
val DiscGradient: List<Color> @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.run { listOf(high, disc, low) }
val DiscRim: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.rim
val OnDisc: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.onDisc

/** The small round buttons beside it ([SideButton]). */
internal val SideDiscColors: SideDisc @Composable @ReadOnlyComposable get() = LocalPalette.current.side

/** What only shows something: feather, new notes, stars, icons, progress and the played part of a waveform. */
val Secondary: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.secondary.mark

/** What is drawn on an area of [Secondary]. */
val OnSecondary: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.secondary.onMark

/** Headings, states and the running time. */
val SecondaryText: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.secondary.text

/** The quietest played bars of a waveform; louder ones brighten towards [Secondary]. */
val SecondaryQuiet: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.secondary.quiet

/** The quiet part of a level meter or seek bar. */
val Wave: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.wave

/** The loudest bars of a waveform that were not played yet; quieter ones fade towards [Wave]. */
val WaveLoud: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.secondary.loud

/** Behind the note that is open, in the list beside it (tablet), behind the chosen settings category and in an active filter. */
val SelectedRow: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.primary.selected

private val LocalModernLook = staticCompositionLocalOf { false }

/** Whether the "Style" setting is the modern look ([AppLook.MODERN]) and not the classic one. */
val ModernLook: Boolean @Composable @ReadOnlyComposable get() = LocalModernLook.current

/** Whether [theme] (the "Theme" setting, see [AppTheme]) means the dark look right now; [colors] are those of "Custom". */
@Composable
fun isDarkTheme(theme: String, colors: AppColors) = AppTheme.isDark(theme, isSystemInDarkTheme(), colors)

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
 * of colors to the other instead of jumping. [colors] are those of the theme "Custom". [look]
 * is the "Style" setting; the colors are the same in both.
 */
@Composable
fun JotterTheme(theme: String = AppTheme.DARK, look: String = AppLook.CLASSIC, colors: AppColors = AppColors(), content: @Composable () -> Unit) {
    val dark = isDarkTheme(theme, colors)
    // 0 = dark, 1 = light. The first picture is in the right theme at once.
    val light by animateFloatAsState(if (dark) 0f else 1f, tween(THEME_FADE_MS), label = "theme")
    val inColors = AppTheme.colors(theme, colors)
    val own by animateFloatAsState(if (inColors != null) 1f else 0f, tween(THEME_FADE_MS), label = "theme in colors")
    // From one theme in colors to another: fades too, starting with what is on screen. The last one stays while it fades out.
    val fade = remember { ColorsFade(custom(inColors ?: colors)) }
    LaunchedEffect(inColors) { inColors?.let { fade.to(custom(it), jump = own == 0f || theme == AppTheme.CUSTOM) } }
    val p = Dark.towards(Light, light).towards(fade.now, own)
    // The message bar at the bottom has the ink as its background: there the color for what is tapped is the other theme's.
    val onInk = if (own < 0.5f) (if (light < 0.5f) Light else Dark).primary.text
    else Color(ColorShades.visible(p.primary.text.toArgb(), listOf(p.ink.toArgb()), ColorShades.TEXT_CONTRAST))
    val scheme = (if (light < 0.5f) darkColorScheme() else lightColorScheme()).copy(
        primary = p.primary.text,
        onPrimary = p.primary.onText,
        primaryContainer = p.tonal,
        onPrimaryContainer = p.ink,
        secondary = p.secondary.text,
        onSecondary = p.secondary.onText,
        secondaryContainer = p.tonal,
        onSecondaryContainer = p.ink,
        tertiary = p.secondary.text,
        onTertiary = p.secondary.onText,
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
        inverseSurface = p.ink,
        inverseOnSurface = p.bg,
        inversePrimary = onInk,
    )
    // Menus and text fields get the rounder corners of the desktop app.
    val shapes = Shapes(extraSmall = RoundedCornerShape(10.dp))
    CompositionLocalProvider(LocalPalette provides p, LocalModernLook provides (look == AppLook.MODERN)) {
        MaterialTheme(colorScheme = scheme, typography = Type, shapes = shapes, content = content)
    }
}

/** The palette of the theme in colors on its way from one to the next. */
private class ColorsFade(start: Palette) {
    private var from = start
    private var target by mutableStateOf(start)
    private val way = Animatable(1f)
    val now: Palette get() = if (way.value >= 1f) target else from.towards(target, way.value)

    /** [jump]: nothing to fade from, or a color that follows the finger. */
    suspend fun to(next: Palette, jump: Boolean) {
        if (next == target) return
        from = now
        if (!jump) way.snapTo(0f)
        target = next
        if (jump) way.snapTo(1f) else way.animateTo(1f, tween(THEME_FADE_MS))
    }
}

private const val THEME_FADE_MS = 260

/** The colors of [theme] for its picture in the settings; "System" gives the light one, its other half is the dark one. */
@Composable
internal fun themeSample(theme: String, own: AppColors): ThemeSample = remember(theme, own) {
    val p = AppTheme.colors(theme, own)?.let(::custom) ?: if (theme == AppTheme.DARK) Dark else Light
    ThemeSample(
        p.bg, p.tonal, p.ink, p.muted, p.primary.mark, p.secondary.mark, lerp(p.bg, p.primary.mark, 0.35f),
        p.primary.run { listOf(high, disc, low) }, p.primary.onDisc,
    )
}
