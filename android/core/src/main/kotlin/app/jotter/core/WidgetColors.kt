package app.jotter.core

import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

/**
 * Colors for a widget whose background the person chose: what is written and drawn on it has to be readable on any color.
 * Colors are Android color ints; what comes in may have any alpha (it is ignored), what goes out is opaque.
 */
object WidgetColors {
    /** Text, quieter text and the accent (feather, dots, stars) on a background. */
    data class Inks(val ink: Int, val muted: Int, val accent: Int)

    /** How bright a color looks, 0 (black) to 1 (white): the relative luminance of WCAG 2. */
    fun luminance(color: Int): Double {
        fun channel(shift: Int): Double {
            val value = ((color shr shift) and 0xFF) / 255.0
            return if (value <= 0.03928) value / 12.92 else ((value + 0.055) / 1.055).pow(2.4)
        }
        return 0.2126 * channel(16) + 0.7152 * channel(8) + 0.0722 * channel(0)
    }

    /** The contrast of two colors, 1 (the same brightness) to 21 (black on white), as WCAG 2 counts it. */
    fun contrast(a: Int, b: Int): Double {
        val x = luminance(a)
        val y = luminance(b)
        return (max(x, y) + 0.05) / (min(x, y) + 0.05)
    }

    /** [a] with a [share] (0..1) of [b] mixed in. */
    fun mix(a: Int, b: Int, share: Double): Int {
        fun channel(shift: Int): Int {
            val from = (a shr shift) and 0xFF
            val to = (b shr shift) and 0xFF
            return (from + (to - from) * share.coerceIn(0.0, 1.0)).roundToInt().coerceIn(0, 255) shl shift
        }
        return OPAQUE or channel(16) or channel(8) or channel(0)
    }

    /**
     * What to write with on [background]: the dark or the light ink, whichever stands out more, each with its accent. The
     * quiet text is the ink with some of the background in it, so that it fits any color; on a background of middling
     * brightness, where even the ink stands out little, it has less of the background. An accent that would hardly show
     * (gold on a golden background) gives way to the ink.
     */
    fun inks(background: Int, darkInk: Int, darkAccent: Int, lightInk: Int, lightAccent: Int): Inks {
        val dark = contrast(darkInk, background) >= contrast(lightInk, background)
        val ink = opaque(if (dark) darkInk else lightInk)
        val accent = opaque(if (dark) darkAccent else lightAccent)
        var share = MUTED_SHARE
        while (share > 0.0 && contrast(mix(ink, background, share), background) < MUTED_CONTRAST) share -= MUTED_STEP
        return Inks(
            ink = ink,
            muted = mix(ink, background, share.coerceAtLeast(0.0)),
            accent = if (contrast(accent, background) >= ACCENT_CONTRAST) accent else ink,
        )
    }

    fun opaque(color: Int): Int = OPAQUE or (color and 0xFFFFFF)

    /** #RRGGBB, as the settings show a color. */
    fun hex(color: Int): String = "#" + (color and 0xFFFFFF).toString(16).uppercase().padStart(6, '0')

    /** The color of a code as [hex] writes it, with or without the #, in any case; null for anything else. */
    fun parse(text: String): Int? {
        val digits = text.trim().removePrefix("#")
        if (digits.length != 6 || digits.any { it !in '0'..'9' && it !in 'a'..'f' && it !in 'A'..'F' }) return null
        return opaque(digits.toInt(16))
    }

    private const val OPAQUE = 0xFF shl 24
    /** How much of the background is in the quiet text, and the contrast it should still have (less of it until it has). */
    private const val MUTED_SHARE = 0.38
    private const val MUTED_CONTRAST = 3.0
    private const val MUTED_STEP = 0.06
    /** Below this contrast to the background the accent is drawn in the ink's color. */
    private const val ACCENT_CONTRAST = 2.0
}
