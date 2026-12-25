package app.jotter.widget

import android.content.Context
import android.content.res.Configuration
import android.os.Build
import android.widget.RemoteViews
import app.jotter.R
import app.jotter.core.WidgetColors

/** The colors of a widget in light or in dark, from res/values and res/values-night. */
class WidgetPalette(val bg: Int, val ink: Int, val muted: Int, val gold: Int) {
    companion object {
        fun load(context: Context, night: Boolean): WidgetPalette {
            val config = Configuration(context.resources.configuration)
            val mode = if (night) Configuration.UI_MODE_NIGHT_YES else Configuration.UI_MODE_NIGHT_NO
            config.uiMode = (config.uiMode and Configuration.UI_MODE_NIGHT_MASK.inv()) or mode
            val themed = context.createConfigurationContext(config)
            return WidgetPalette(
                bg = themed.getColor(R.color.widget_bg),
                ink = themed.getColor(R.color.widget_ink),
                muted = themed.getColor(R.color.widget_muted),
                gold = themed.getColor(R.color.widget_gold),
            )
        }
    }
}

/**
 * Colors the views of a widget for its theme. With "System" both colors go along from Android 12 on and the home screen picks
 * the right one, also when the phone changes between light and dark later; before Android 12 the color of this moment is set
 * (the app draws the widgets again when the phone changes while it runs).
 *
 * With "Custom" the background is [background], and what stands on it takes the colors that can be read there
 * ([WidgetColors.inks]).
 */
class WidgetSkin(context: Context, theme: WidgetTheme, background: Int) {
    private val light = WidgetPalette.load(context, night = false)
    private val dark = WidgetPalette.load(context, night = true)
    private val systemNight =
        context.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES
    private val fixed: WidgetPalette? = when (theme) {
        WidgetTheme.Light -> light
        WidgetTheme.Dark -> dark
        WidgetTheme.System -> null
        // The light widgets write in a dark ink, the dark ones in a light ink.
        WidgetTheme.Custom ->
            WidgetColors.inks(background, darkInk = light.ink, darkAccent = light.gold, lightInk = dark.ink, lightAccent = dark.gold)
                .let { WidgetPalette(bg = WidgetColors.opaque(background), ink = it.ink, muted = it.muted, gold = it.accent) }
    }

    /** The palette of this moment: for a color that is mixed in code. */
    val now: WidgetPalette get() = fixed ?: if (systemNight) dark else light

    fun text(views: RemoteViews, id: Int, color: (WidgetPalette) -> Int) = set(views, id, "setTextColor", color)

    /** For an ImageView: the whole image takes the color. */
    fun tint(views: RemoteViews, id: Int, color: (WidgetPalette) -> Int) = set(views, id, "setColorFilter", color)

    private fun set(views: RemoteViews, id: Int, method: String, color: (WidgetPalette) -> Int) {
        val palette = fixed
        when {
            palette != null -> views.setInt(id, method, color(palette))
            Build.VERSION.SDK_INT >= 31 -> views.setColorInt(id, method, color(light), color(dark))
            else -> views.setInt(id, method, color(if (systemNight) dark else light))
        }
    }
}
