package app.jotter.widget

import android.content.Context
import android.content.SharedPreferences
import app.jotter.core.AppColors
import app.jotter.core.AppTheme
import app.jotter.core.WidgetFilter
import app.jotter.core.WidgetLayout

/** The record widget with a background, or the button alone. */
enum class WidgetShape(val id: String) {
    Tile("tile"), Button("button");

    companion object {
        fun fromId(id: String?) = entries.firstOrNull { it.id == id } ?: Tile
    }
}

/**
 * How a round button looks: the gold disc of the phone app, the red one of the watch, or a dark disc with a fine rim and
 * its symbol in gold or red. The record button and the stop button each have their own.
 */
enum class ButtonColor(val id: String) {
    Gold("gold"), Red("red"), DarkGold("dark_gold"), DarkRed("dark_red");

    val dark get() = this == DarkGold || this == DarkRed
    val red get() = this == Red || this == DarkRed

    companion object {
        fun fromId(id: String?) = entries.firstOrNull { it.id == id } ?: Gold
    }
}

/** The themes of the app, for each widget on its own. System follows the phone; Custom follows the app until colors were set here. */
enum class WidgetTheme(val id: String) {
    System(AppTheme.SYSTEM), Light(AppTheme.LIGHT), Dark(AppTheme.DARK), Custom(AppTheme.CUSTOM),
    Ink(AppTheme.INK), Aurora(AppTheme.AURORA), Sunset(AppTheme.SUNSET), Paper(AppTheme.PAPER);

    companion object {
        fun fromId(id: String?) = entries.firstOrNull { it.id == id } ?: System
    }
}

/** How see-through a widget's background is when nothing else was chosen, in percent. */
const val DEFAULT_TRANSPARENCY = 25

/**
 * "Round corners" was never touched: the corners are the ones the widgets always had (the list those of the system, the
 * tile 22dp). Otherwise the setting is a radius in dp, in steps of [CORNERS_STEP].
 */
const val DEFAULT_CORNERS = -1
const val CORNERS_STEP = 4
const val LIST_CORNERS_MAX = 32
/** At this value the tile is a circle. */
const val TILE_CORNERS_MAX = 40

data class RecordWidgetOptions(
    val shape: WidgetShape = WidgetShape.Tile,
    /** The Jotter feather in the corner of the tile. */
    val feather: Boolean = true,
    /** The record button. */
    val color: ButtonColor = ButtonColor.Gold,
    /** The stop button, shown while a recording runs. */
    val stop: ButtonColor = ButtonColor.Gold,
    /** Of the tile's background, 0 (solid) to 100 (only the content is left). */
    val transparency: Int = DEFAULT_TRANSPARENCY,
    val theme: WidgetTheme = WidgetTheme.System,
    /** The widget's own colors for [WidgetTheme.Custom]; null as long as it follows those of the app. */
    val own: AppColors? = null,
    /** The tile's corners in dp, up to [TILE_CORNERS_MAX]; [DEFAULT_CORNERS] for the ones it always had. */
    val corners: Int = DEFAULT_CORNERS,
) {
    /** The tile is a circle: there is no corner left for the feather. */
    val round get() = corners >= TILE_CORNERS_MAX
}

data class ListWidgetOptions(
    val layout: WidgetLayout = WidgetLayout.App,
    /** The record button. */
    val color: ButtonColor = ButtonColor.Gold,
    /** The stop button, shown while a recording runs. */
    val stop: ButtonColor = ButtonColor.Gold,
    /** Of the background, 0 (solid) to 100 (only the content is left). */
    val transparency: Int = DEFAULT_TRANSPARENCY,
    val theme: WidgetTheme = WidgetTheme.System,
    /** The widget's own colors for [WidgetTheme.Custom]; null as long as it follows those of the app. */
    val own: AppColors? = null,
    /** The corners in dp, up to [LIST_CORNERS_MAX]; [DEFAULT_CORNERS] for the ones the system gives widgets. */
    val corners: Int = DEFAULT_CORNERS,
    /** The filters "Unread", star and ">2m" ([WidgetStore.filter] says which are on). */
    val filters: Boolean = false,
    /** The button that adds audio files. */
    val addAudio: Boolean = false,
)

/** The settings of every widget on the home screen, each under the id the home screen gave it. */
class WidgetStore(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("jotter_widgets", Context.MODE_PRIVATE)

    /** Whether the widget was set up before: its settings screen then says Save, not Add. */
    fun known(id: Int) = prefs.contains("$id.color")

    fun record(id: Int) = RecordWidgetOptions(
        shape = WidgetShape.fromId(prefs.getString("$id.shape", null)),
        feather = prefs.getBoolean("$id.feather", true),
        color = ButtonColor.fromId(prefs.getString("$id.color", null)),
        stop = stop(id),
        transparency = prefs.getInt("$id.transparency", DEFAULT_TRANSPARENCY).coerceIn(0, 100),
        theme = WidgetTheme.fromId(prefs.getString("$id.theme", null)),
        own = own(id),
        corners = prefs.getInt("$id.corners", DEFAULT_CORNERS),
    )

    fun save(id: Int, o: RecordWidgetOptions) = prefs.edit()
        .putString("$id.shape", o.shape.id)
        .putBoolean("$id.feather", o.feather)
        .putString("$id.color", o.color.id)
        .putString("$id.stop", o.stop.id)
        .putInt("$id.transparency", o.transparency.coerceIn(0, 100))
        .putString("$id.theme", o.theme.id)
        .own(id, o.own)
        .putInt("$id.corners", o.corners)
        .apply()

    fun list(id: Int) = ListWidgetOptions(
        layout = WidgetLayout.fromId(prefs.getString("$id.layout", null)),
        color = ButtonColor.fromId(prefs.getString("$id.color", null)),
        stop = stop(id),
        transparency = prefs.getInt("$id.transparency", DEFAULT_TRANSPARENCY).coerceIn(0, 100),
        theme = WidgetTheme.fromId(prefs.getString("$id.theme", null)),
        own = own(id),
        corners = prefs.getInt("$id.corners", DEFAULT_CORNERS),
        filters = prefs.getBoolean("$id.filters", false),
        addAudio = prefs.getBoolean("$id.addAudio", false),
    )

    fun save(id: Int, o: ListWidgetOptions) = prefs.edit()
        .putString("$id.layout", o.layout.id)
        .putString("$id.color", o.color.id)
        .putString("$id.stop", o.stop.id)
        .putInt("$id.transparency", o.transparency.coerceIn(0, 100))
        .putString("$id.theme", o.theme.id)
        .own(id, o.own)
        .putInt("$id.corners", o.corners)
        .putBoolean("$id.filters", o.filters)
        .putBoolean("$id.addAudio", o.addAudio)
        .apply()

    /**
     * The widget's own colors, null while it follows the app. A widget from the time "Custom" was only a background keeps it,
     * with the gold it always had.
     */
    private fun own(id: Int): AppColors? {
        fun color(name: String) = "$id.$name".takeIf { prefs.contains(it) }?.let { prefs.getInt(it, 0) }
        val before = prefs.getString("$id.theme", null) == WidgetTheme.Custom.id && prefs.contains("$id.background")
        return if (prefs.getBoolean("$id.own", before)) AppColors.stored(color("primary"), color("secondary"), color("background")) else null
    }

    private fun SharedPreferences.Editor.own(id: Int, colors: AppColors?) = putBoolean("$id.own", colors != null).apply {
        if (colors != null) putInt("$id.primary", colors.primary).putInt("$id.secondary", colors.secondary).putInt("$id.background", colors.page)
    }

    /** The filters that are on in a list widget; they stay on until they are tapped again. */
    fun filter(id: Int) = WidgetFilter(
        unread = prefs.getBoolean("$id.unreadOnly", false),
        starred = prefs.getBoolean("$id.starredOnly", false),
        long = prefs.getBoolean("$id.longOnly", false),
    )

    fun save(id: Int, f: WidgetFilter) = prefs.edit()
        .putBoolean("$id.unreadOnly", f.unread)
        .putBoolean("$id.starredOnly", f.starred)
        .putBoolean("$id.longOnly", f.long)
        .apply()

    /** How many recordings of the widgets' list are unread, for the filter "Unread 3". */
    fun unread() = prefs.getInt("unread", 0)
    fun unread(count: Int) = prefs.edit().putInt("unread", count).apply()

    /** A widget set up before the stop button had a look of its own keeps the one of its record button. */
    private fun stop(id: Int) = ButtonColor.fromId(prefs.getString("$id.stop", null) ?: prefs.getString("$id.color", null))

    /** The height the home screen gave a list widget, in dp; 0 until it said. A low widget shows compact rows. */
    fun height(id: Int) = prefs.getInt("$id.height", 0)
    fun width(id: Int) = prefs.getInt("$id.width", 0)

    fun saveSize(id: Int, width: Int, height: Int) = prefs.edit().putInt("$id.width", width).putInt("$id.height", height).apply()

    /** The day (ISO date) the rows of the list widgets were last drawn: their headings say Today and Yesterday. */
    fun drawnOn(): String = prefs.getString("drawn", "").orEmpty()
    fun drawnOn(day: String) = prefs.edit().putString("drawn", day).apply()

    /** The widget was taken off the home screen. */
    fun forget(id: Int) {
        val editor = prefs.edit()
        prefs.all.keys.filter { it.startsWith("$id.") }.forEach { editor.remove(it) }
        editor.apply()
    }
}
