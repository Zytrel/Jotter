package app.jotter.wear

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.wear.tiles.TileService
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.tasks.await
import org.json.JSONObject

/**
 * How the app and the tile look: taken over from "UI / Theme" in the phone app (docs/wear-protocol.md, "Look"). There is nothing to
 * set on the watch. Without a word from the phone, or from one that is too old for it, everything looks as it always did.
 */
data class WatchLook(
    /** The style "Modern": flat buttons, square ones for recording, rows in groups. Otherwise "Classic". */
    val modern: Boolean = false,
    val colors: LookColors = LookColors(),
) {
    companion object {
        /** Null for something that is not a look. A style this app does not know is "Classic"; a color it does not get is its own. */
        fun parse(text: String): WatchLook? = runCatching {
            val o = JSONObject(text)
            if (o.optInt("v") != 1) return null
            val said = o.optJSONObject("colors")
            WatchLook(modern = o.optString("style") == "modern", colors = LookColors.of { name -> said?.optString(name)?.let(::color) })
        }.getOrNull()

        private fun color(text: String): Int? =
            if (HEX.matches(text)) (0xFF000000 or text.drop(1).toLong(16)).toInt() else null

        private val HEX = Regex("#[0-9a-fA-F]{6}")
    }
}

/**
 * The colors, opaque Android color ints. The defaults are Jotter's graphite and gold, the same as in the phone app and in
 * Jotter.App/Themes/Dark.xaml. "Primary" is for what is tapped, "secondary" for what only shows something, as in the phone app,
 * which also sees to it that everything can be read.
 */
data class LookColors(
    val page: Int = 0xFF1B1D20.toInt(),
    /** Behind the rows of a list. */
    val surface: Int = 0xFF222427.toInt(),
    /** The small dark buttons of "Classic", from top to bottom, and while they are pressed. */
    val buttonHigh: Int = 0xFF3A3D43.toInt(),
    val buttonLow: Int = 0xFF24272B.toInt(),
    val pressedHigh: Int = 0xFF4A4538.toInt(),
    val pressedLow: Int = 0xFF363226.toInt(),
    /** The flat buttons of "Modern"; pressed they are [buttonHigh]. */
    val tonal: Int = 0xFF2B2E32.toInt(),
    /** Behind the bin of a row. */
    val badge: Int = 0xFF35383D.toInt(),
    val ink: Int = 0xFFECEAE4.toInt(),
    val muted: Int = 0xFFA3A6AC.toInt(),
    /** Confirming that something is thrown away: always red. */
    val danger: Int = 0xFFE0867C.toInt(),
    val dangerHigh: Int = 0xFF4A3838.toInt(),
    val dangerLow: Int = 0xFF362828.toInt(),
    val error: Int = 0xFFFF8A80.toInt(),
    val primary: Int = GOLD,
    val primaryHigh: Int = GOLD_HIGH,
    val primaryLow: Int = GOLD_LOW,
    /** The light rim at the top of the big button. */
    val primaryShine: Int = 0xFFFFF0C8.toInt(),
    val primaryText: Int = GOLD_TEXT,
    val onPrimary: Int = 0xFF1B1D20.toInt(),
    val secondary: Int = GOLD,
    val secondaryHigh: Int = GOLD_HIGH,
    val secondaryLow: Int = GOLD_LOW,
    val secondaryText: Int = GOLD_TEXT,
) {
    companion object {
        private const val GOLD = 0xFFE0B050.toInt()
        private const val GOLD_HIGH = 0xFFF0CB7A.toInt()
        private const val GOLD_LOW = 0xFFC4903A.toInt()
        private const val GOLD_TEXT = 0xFFE6BC66.toInt()

        /** The names are those of the protocol; [said] is null for a color the phone did not mention. */
        fun of(said: (String) -> Int?): LookColors {
            val own = LookColors()
            return LookColors(
                page = said("page") ?: own.page,
                surface = said("surface") ?: own.surface,
                buttonHigh = said("buttonHigh") ?: own.buttonHigh,
                buttonLow = said("buttonLow") ?: own.buttonLow,
                pressedHigh = said("pressedHigh") ?: own.pressedHigh,
                pressedLow = said("pressedLow") ?: own.pressedLow,
                tonal = said("tonal") ?: own.tonal,
                badge = said("badge") ?: own.badge,
                ink = said("ink") ?: own.ink,
                muted = said("muted") ?: own.muted,
                danger = said("danger") ?: own.danger,
                dangerHigh = said("dangerHigh") ?: own.dangerHigh,
                dangerLow = said("dangerLow") ?: own.dangerLow,
                error = said("error") ?: own.error,
                primary = said("primary") ?: own.primary,
                primaryHigh = said("primaryHigh") ?: own.primaryHigh,
                primaryLow = said("primaryLow") ?: own.primaryLow,
                primaryShine = said("primaryShine") ?: own.primaryShine,
                primaryText = said("primaryText") ?: own.primaryText,
                onPrimary = said("onPrimary") ?: own.onPrimary,
                secondary = said("secondary") ?: own.secondary,
                secondaryHigh = said("secondaryHigh") ?: own.secondaryHigh,
                secondaryLow = said("secondaryLow") ?: own.secondaryLow,
                secondaryText = said("secondaryText") ?: own.secondaryText,
            )
        }
    }
}

/** The look the phone last asked for. It is kept here, so that it is there from the first picture on and without the phone. */
class LookStore private constructor(private val context: Context) {
    private val prefs = context.getSharedPreferences("look", Context.MODE_PRIVATE)

    /** Compose draws anew when it changes. */
    var look by mutableStateOf(prefs.getString(KEY, null)?.let(WatchLook::parse) ?: WatchLook())
        private set

    /** What the phone says. Something this app cannot read changes nothing. Any thread. */
    @Synchronized
    fun take(text: String) {
        val next = WatchLook.parse(text) ?: return
        prefs.edit().putString(KEY, text).apply()
        if (next == look) return
        look = next
        TileService.getUpdater(context).requestUpdate(RecordTileService::class.java)
    }

    /**
     * Reads what Google Play services already hold: they tell about it only once, and that may have been before this version of
     * the app was installed.
     */
    suspend fun catchUp() {
        try {
            val items = Wearable.getDataClient(context).dataItems.await()
            try {
                items.filter { it.uri.path == Protocol.LOOK_PATH }.forEach { item -> item.data?.let { take(String(it, Charsets.UTF_8)) } }
            } finally {
                items.release()
            }
        } catch (e: kotlinx.coroutines.CancellationException) {
            throw e
        } catch (e: Exception) {
            android.util.Log.i("Jotter", "No look from the phone: ${e.message}")
        }
    }

    companion object {
        private const val KEY = "look"

        @Volatile private var instance: LookStore? = null

        fun get(context: Context): LookStore =
            instance ?: synchronized(this) { instance ?: LookStore(context.applicationContext).also { instance = it } }
    }
}
