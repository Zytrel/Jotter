package app.jotter.widget

import android.content.Context
import android.content.res.Configuration
import android.graphics.drawable.Icon
import android.os.Build
import android.widget.RemoteViews
import app.jotter.R
import app.jotter.core.AppColors
import app.jotter.core.AppTheme
import app.jotter.core.ColorShades
import app.jotter.core.WidgetColors
import app.jotter.data.SettingsStore

/** The colors of a widget in light or in dark, from res/values and res/values-night. [active] is the rim of a filter that is on. */
class WidgetPalette(val bg: Int, val ink: Int, val muted: Int, val gold: Int, val active: Int = gold) {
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
 * A theme in colors brings its background, and what stands on it takes the colors that can be read there ([WidgetColors.inks]).
 * "Custom" has the colors of the widget ([own]), or those of the app while it has none.
 */
class WidgetSkin(private val context: Context, theme: WidgetTheme, own: AppColors?) {
    private val light = WidgetPalette.load(context, night = false)
    private val dark = WidgetPalette.load(context, night = true)
    private val systemNight =
        context.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES
    /** The colors of a theme in colors; null for the graphite, light gray and gold of the others. */
    val colors: AppColors? = when (theme) {
        WidgetTheme.Custom -> own ?: ofApp(context)
        else -> AppTheme.colors(theme.id, AppColors())
    }
    private val fixed: WidgetPalette? = when (theme) {
        WidgetTheme.Light -> light
        WidgetTheme.Dark -> dark
        else -> colors?.let(::palette)
    }

    /** The color of the record button and of the stop button; null for gold, which has pictures of its own. */
    val button: Int? = colors?.primary?.takeIf { it != AppColors.GOLD }

    /** The light widgets write in a dark ink, the dark ones in a light ink. */
    private fun palette(c: AppColors): WidgetPalette {
        val inks = WidgetColors.inks(c.page, darkInk = light.ink, darkAccent = light.gold, lightInk = dark.ink, lightAccent = dark.gold)
        fun mark(color: Int) = if (color == AppColors.GOLD) inks.accent else ColorShades.visible(color, listOf(c.page), ColorShades.MARK_CONTRAST)
        return WidgetPalette(bg = WidgetColors.opaque(c.page), ink = inks.ink, muted = inks.muted, gold = mark(c.secondary), active = mark(c.primary))
    }

    /** The palette of this moment: for a color that is mixed in code. */
    val now: WidgetPalette get() = fixed ?: if (systemNight) dark else light

    fun text(views: RemoteViews, id: Int, color: (WidgetPalette) -> Int) = set(views, id, "setTextColor", color)

    /** For an ImageView: the whole image takes the color. */
    fun tint(views: RemoteViews, id: Int, color: (WidgetPalette) -> Int) = set(views, id, "setColorFilter", color)

    /** The Jotter feather ([picture]) in an ImageView, in the gradient of the logo. */
    fun feather(views: RemoteViews, id: Int, picture: Int, sizeDp: Int) {
        fun drawn(palette: WidgetPalette) = FeatherArt.feather(context, picture, palette.gold, palette.bg, sizeDp)
        if (fixed == null && Build.VERSION.SDK_INT >= 31) views.setIcon(id, "setImageIcon", Icon.createWithBitmap(drawn(light)), Icon.createWithBitmap(drawn(dark)))
        else views.setImageViewBitmap(id, drawn(now))
    }

    private fun set(views: RemoteViews, id: Int, method: String, color: (WidgetPalette) -> Int) {
        val palette = fixed
        when {
            palette != null -> views.setInt(id, method, color(palette))
            Build.VERSION.SDK_INT >= 31 -> views.setColorInt(id, method, color(light), color(dark))
            else -> views.setInt(id, method, color(if (systemNight) dark else light))
        }
    }

    companion object {
        /** The colors of the theme "Custom" in the app: a widget on "Custom" starts with them and follows them. */
        fun ofApp(context: Context): AppColors {
            val s = SettingsStore(context).load()
            val night = context.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES
            return AppTheme.custom(s.theme, s.colors, night)
        }
    }
}
