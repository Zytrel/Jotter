package app.jotter.core

import app.jotter.core.WidgetColors.mix

/**
 * The colors of the Jotter feather without its icon around it, from top to bottom: like the logo it is bright at the tip and
 * has its full color at the nib. With the gold on a dark background these are the colors of the logo itself. On a light
 * background that would hardly show; there the feather starts in its color and gets darker.
 */
object FeatherShades {
    /** Where the three colors stand between top (0) and bottom (1). */
    val STOPS = floatArrayOf(0f, 0.55f, 1f)

    fun of(accent: Int, background: Int): IntArray =
        if (WidgetColors.luminance(accent) > WidgetColors.luminance(background)) intArrayOf(mix(accent, WHITE, 0.93), mix(accent, WHITE, 0.72), WidgetColors.opaque(accent))
        else intArrayOf(mix(accent, WHITE, 0.12), WidgetColors.opaque(accent), mix(accent, BLACK, 0.42))

    private const val WHITE = 0xFFFFFFFF.toInt()
    private const val BLACK = 0xFF000000.toInt()
}
