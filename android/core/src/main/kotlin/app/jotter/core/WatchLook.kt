package app.jotter.core

import app.jotter.core.WidgetColors.mix
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

/**
 * What the watch app takes over from "UI / Theme" (docs/wear-protocol.md, "Look"): the style, and the colors of the theme
 * "Custom". Everything is worked out here, so that the watch only has to draw. A color that is left out is the watch's own.
 *
 * System, light and dark change nothing there: the watch app is always dark. Its screen stays on while recording, and a black
 * rim blends into the bezel. For the same reason a bright background of the person's own is darkened and keeps its hue.
 */
object WatchLook {
    /** The data item, phone to watch. The system keeps it and hands it over when the watch comes within reach. */
    const val PATH = "/jotter/look/v1"

    fun payload(theme: String, look: String, colors: AppColors): String {
        val fields = linkedMapOf<String, JsonElement>("v" to JsonPrimitive(1), "style" to JsonPrimitive(look))
        val own = AppTheme.colors(theme, colors)?.let { colors(it) }.orEmpty()
        if (own.isNotEmpty()) fields["colors"] = JsonObject(own.mapValues { JsonPrimitive(WidgetColors.hex(it.value)) })
        return JsonObject(fields).toString()
    }

    /** The background on the watch: the chosen one, darkened until light words read well on it. */
    fun page(background: Int): Int = ColorShades.visible(background, listOf(WHITE), DARK_CONTRAST)

    /** With graphite and gold nothing is left to say: that is how the watch looks anyway. */
    fun colors(colors: AppColors): Map<String, Int> {
        val page = page(colors.page)
        val graphite = page == AppColors.GRAPHITE
        val around = PageColors.of(page)
        val surface = mix(page, WHITE, 0.03)
        val buttonHigh = mix(page, WHITE, 0.14)
        val buttonLow = mix(page, WHITE, 0.04)
        val areas = listOf(page, surface, buttonHigh)
        val danger = ColorShades.visible(RED, areas, ColorShades.TEXT_CONTRAST)
        val result = linkedMapOf<String, Int>()
        if (!graphite) {
            result["page"] = page
            result["surface"] = surface
            result["buttonHigh"] = buttonHigh
            result["buttonLow"] = buttonLow
            result["tonal"] = mix(page, WHITE, 0.07)
            result["badge"] = mix(page, WHITE, 0.115)
            result["ink"] = around.ink
            result["muted"] = ColorShades.visible(around.muted, areas, ColorShades.TEXT_CONTRAST)
            result["danger"] = danger
            result["dangerHigh"] = mix(buttonHigh, danger, PRESSED)
            result["dangerLow"] = mix(buttonLow, danger, PRESSED)
            result["error"] = ColorShades.visible(around.danger, areas, ColorShades.TEXT_CONTRAST)
        }
        if (!graphite || colors.primary != AppColors.GOLD) {
            val shown = tint("primary", colors.primary, areas, result)
            result["onPrimary"] = ColorShades.ink(shown)
            result["primaryShine"] = mix(shown, WHITE, 0.75)
            result["pressedHigh"] = mix(buttonHigh, shown, PRESSED)
            result["pressedLow"] = mix(buttonLow, shown, PRESSED)
        }
        if (!graphite || colors.secondary != AppColors.GOLD) tint("secondary", colors.secondary, areas, result)
        return result
    }

    private fun tint(name: String, color: Int, areas: List<Int>, into: MutableMap<String, Int>): Int {
        val shown = ColorShades.visible(color, areas, ColorShades.MARK_CONTRAST)
        into[name] = shown
        into[name + "High"] = mix(shown, WHITE, 0.24)
        into[name + "Low"] = mix(shown, BLACK, 0.14)
        into[name + "Text"] = ColorShades.visible(color, areas, ColorShades.TEXT_CONTRAST)
        return shown
    }

    private const val WHITE = 0xFFFFFFFF.toInt()
    private const val BLACK = 0xFF000000.toInt()
    private const val RED = 0xFFE0867C.toInt()
    /** How much of its color a pressed button takes on. */
    private const val PRESSED = 0.1
    /** To white; graphite has 17. */
    private const val DARK_CONTRAST = 14.0
}
