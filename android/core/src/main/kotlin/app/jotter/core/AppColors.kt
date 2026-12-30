package app.jotter.core

import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * The colors of the theme "Custom" ([AppTheme.CUSTOM]), opaque Android color ints. [primary] is for what is tapped (record and
 * play, switches, active filters, links), [secondary] for what only shows something (feather, dots, stars, icons, headings,
 * waveform). [background] is null until "Custom" is chosen for the first time: it then starts with the one on screen. The colors
 * are kept while another theme is chosen, so that switching back brings them again.
 */
data class AppColors(val primary: Int = GOLD, val secondary: Int = GOLD, val background: Int? = null) {
    /** The background, also before one was ever chosen. */
    val page: Int get() = background ?: GRAPHITE

    companion object {
        /** The gold of the feather icon: what the two colors start with. */
        const val GOLD = 0xFFE0B050.toInt()
        /** The background of the dark theme. */
        const val GRAPHITE = 0xFF1B1D20.toInt()
        /** The background of the light theme. */
        const val LIGHT_PAGE = 0xFFF6F6F7.toInt()

        /** What the settings hold; a color that was never chosen is null. */
        fun stored(primary: Int?, secondary: Int?, background: Int?) =
            AppColors(WidgetColors.opaque(primary ?: GOLD), WidgetColors.opaque(secondary ?: GOLD), background?.let { WidgetColors.opaque(it) })
    }
}

/** Everything around the two colors, made from a background of the person's own; the names are those of ui/Theme.kt. */
data class PageColors(
    val page: Int, val panel: Int, val raised: Int, val tonal: Int, val line: Int,
    val ink: Int, val muted: Int, val danger: Int, val wave: Int,
) {
    companion object {
        /** Whether white words read better on [background] than black ones. */
        fun isDark(background: Int) = WidgetColors.contrast(WHITE, background) >= WidgetColors.contrast(BLACK, background)

        /**
         * Cards and menus stand out from the page as in the two themes: lighter on a dark page; darker, or lighter where they
         * lie on top, on a light one. On a page of middling brightness that would cost the words their contrast, so there
         * they go the other way.
         */
        fun of(background: Int): PageColors {
            val page = WidgetColors.opaque(background)
            val dark = isDark(page)
            val best = if (dark) WHITE else BLACK
            val shares = if (dark) listOf(0.03, 0.07, 0.07) else listOf(0.04, 0.0, 0.085)
            val other = if (dark) BLACK else WHITE
            val towards = if (shares.all { WidgetColors.contrast(best, WidgetColors.mix(page, best, it)) >= ColorShades.TEXT_CONTRAST }) best else other
            val panel = WidgetColors.mix(page, towards, shares[0])
            val raised = if (dark) WidgetColors.mix(page, towards, shares[1]) else WidgetColors.mix(page, WHITE, 0.5)
            val tonal = WidgetColors.mix(page, towards, shares[2])
            val areas = listOf(page, panel, raised, tonal)
            val ink = ColorShades.visible(if (dark) LIGHT_INK else DARK_INK, areas, INK_CONTRAST)
            return PageColors(
                page, panel, raised, tonal, line = WidgetColors.mix(page, ink, 0.14),
                ink = ink, muted = ColorShades.visible(WidgetColors.mix(ink, page, 0.32), areas, ColorShades.TEXT_CONTRAST),
                danger = ColorShades.visible(if (dark) LIGHT_RED else DARK_RED, areas, ColorShades.TEXT_CONTRAST),
                wave = WidgetColors.mix(page, ink, 0.26),
            )
        }

        private const val WHITE = 0xFFFFFFFF.toInt()
        private const val BLACK = 0xFF000000.toInt()
        private const val LIGHT_INK = 0xFFECEAE4.toInt()
        private const val DARK_INK = 0xFF1F2124.toInt()
        private const val LIGHT_RED = 0xFFFF8A80.toInt()
        private const val DARK_RED = 0xFFB3261E.toInt()
        /** What the ink should have; where no color has that much, it is plain white or black. */
        private const val INK_CONTRAST = 7.0
    }
}

/** The small round buttons beside the big one, made from a background of the person's own: a curved disc, as on the watch. */
data class SideColors(
    /** The top and the bottom of the disc. */
    val high: Int, val low: Int,
    /** What is drawn on it. */
    val sign: Int,
) {
    companion object {
        /** The disc on [page] with a sign of [color]. It stays close to the page, but never where the sign would be hard to see. */
        fun of(page: Int, color: Int): SideColors {
            val dark = PageColors.isDark(page)
            fun shows(area: Int) = WidgetColors.contrast(if (dark) WHITE else BLACK, area) >= ColorShades.TEXT_CONTRAST
            // Lighter at the top by the same amount on every page, as far as there is room up to white.
            val darkest = listOf(16, 8, 0).minOf { (page shr it) and 0xFF }
            val lighter = WidgetColors.mix(page, WHITE, min(0.85, LIFT / max(1, 255 - darkest)))
            val lift = shows(lighter)
            val high = if (lift) lighter else page
            val low = if (!lift) WidgetColors.mix(page, BLACK, 0.14)
            else if (dark) WidgetColors.mix(page, WHITE, 0.04)
            else WidgetColors.mix(page, BLACK, 0.075).takeIf { shows(it) } ?: page
            return SideColors(high, low, ColorShades.visible(color, listOf(page, high, low), ColorShades.TEXT_CONTRAST))
        }

        private const val WHITE = 0xFFFFFFFF.toInt()
        private const val BLACK = 0xFF000000.toInt()
        /** How much lighter the top is, in steps of a color channel: from the page of the dark theme to the disc of the watch. */
        private const val LIFT = 32.0
    }
}

/**
 * What a chosen color becomes in one theme. The color itself is used wherever it shows well enough; where it does not, it
 * gets brighter (dark theme) or darker (light theme) and keeps its hue: a little for areas, more for signs, most for words.
 */
data class ColorShades(
    /** Large areas such as the record button, and what is drawn on them. */
    val fill: Int, val onFill: Int,
    /** The top and the bottom of the round button's soft gradient. */
    val high: Int, val low: Int,
    /** Dots, stars, icons and lines, and what is drawn on an area of this color. */
    val mark: Int, val onMark: Int,
    /** Words, and what is written on an area of this color. */
    val text: Int, val onText: Int,
    /** The quiet bars of the played part of a waveform, and the loud ones of the part to come. */
    val quiet: Int, val loud: Int,
    /** Behind what is chosen. */
    val selected: Int,
) {
    companion object {
        /** The shades of [color] on a page of these backgrounds; [wave] is the color of a waveform's quiet bars. */
        fun of(color: Int, page: Int, panel: Int, raised: Int, wave: Int): ColorShades {
            val on = listOf(page, panel, raised)
            val fill = visible(color, on, FILL_CONTRAST)
            val mark = visible(color, on, MARK_CONTRAST)
            val selected = WidgetColors.mix(page, mark, 0.16)
            val text = visible(color, on + selected, TEXT_CONTRAST)
            return ColorShades(
                fill = fill, onFill = ink(fill),
                high = WidgetColors.mix(fill, WHITE, 0.24), low = WidgetColors.mix(fill, BLACK, 0.14),
                mark = mark, onMark = ink(mark),
                text = text, onText = ink(text),
                quiet = WidgetColors.mix(page, mark, 0.62), loud = WidgetColors.mix(wave, mark, 0.35),
                selected = selected,
            )
        }

        /** Dark or white, whichever reads better on [color]. */
        fun ink(color: Int): Int = if (WidgetColors.contrast(DARK_INK, color) >= WidgetColors.contrast(WHITE, color)) DARK_INK else WHITE

        /** [color], or the nearest one of its hue that has at least this [contrast] to each of the [backgrounds]. */
        fun visible(color: Int, backgrounds: List<Int>, contrast: Double): Int {
            fun shows(c: Int) = backgrounds.all { WidgetColors.contrast(c, it) >= contrast }
            var shown = WidgetColors.opaque(color)
            if (shows(shown)) return shown
            val brighter = PageColors.isDark(backgrounds.first())
            var (hue, saturation, value) = hsv(shown)
            while (!shows(shown)) {
                when {
                    !brighter -> value -= STEP
                    // As bright as this color gets; from here on it only gets paler.
                    value < 1.0 -> value += STEP
                    else -> saturation -= STEP
                }
                if (value < 0.0 || saturation < 0.0) return if (brighter) WHITE else BLACK
                value = min(value, 1.0)
                shown = color(hue, saturation, value)
            }
            return shown
        }

        /** Hue (0 to 6), saturation and brightness (0 to 1). */
        private fun hsv(color: Int): Triple<Double, Double, Double> {
            val (r, g, b) = listOf(16, 8, 0).map { ((color shr it) and 0xFF) / 255.0 }
            val most = max(r, max(g, b))
            val range = most - min(r, min(g, b))
            val hue = when {
                range == 0.0 -> 0.0
                most == r -> ((g - b) / range + 6) % 6
                most == g -> (b - r) / range + 2
                else -> (r - g) / range + 4
            }
            return Triple(hue, if (most == 0.0) 0.0 else range / most, most)
        }

        private fun color(hue: Double, saturation: Double, value: Double): Int {
            fun channel(offset: Int, shift: Int): Int {
                val k = (offset + hue) % 6
                return ((value - value * saturation * min(k, min(4 - k, 1.0)).coerceAtLeast(0.0)) * 255).roundToInt().coerceIn(0, 255) shl shift
            }
            return WidgetColors.opaque(channel(5, 16) or channel(3, 8) or channel(1, 0))
        }

        private const val WHITE = 0xFFFFFFFF.toInt()
        private const val BLACK = 0xFF000000.toInt()
        private const val DARK_INK = 0xFF1B1D20.toInt()
        private const val STEP = 0.01
        const val FILL_CONTRAST = 1.8
        const val MARK_CONTRAST = 2.5
        const val TEXT_CONTRAST = 4.5
    }
}
