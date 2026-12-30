package app.jotter.widget

import android.Manifest
import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.os.Build
import android.os.SystemClock
import android.util.TypedValue
import android.widget.RemoteViews
import androidx.core.content.ContextCompat
import app.jotter.MainActivity
import app.jotter.R
import app.jotter.audio.Recorder
import app.jotter.audio.RecorderState
import app.jotter.audio.RecordingService
import kotlinx.coroutines.Job
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/** What the record widget and the list widget share: what a tap does, the look of the record button, when they are redrawn. */
object Widgets {
    /** Extra of the intent that opens the app: the note (its file name without extension) to show. */
    const val EXTRA_NOTE = "app.jotter.widget.NOTE"

    /** Extra of the intent that opens the app: start a recording there (the microphone has to be allowed first). */
    const val EXTRA_RECORD = "app.jotter.widget.RECORD"

    /** Extra of the intent that opens the app: choose audio files to add. A widget cannot show the file selection itself. */
    const val EXTRA_ADD_AUDIO = "app.jotter.widget.ADD_AUDIO"

    private val scope = MainScope()

    /**
     * Call once when the app's process starts. The widgets follow the recorder from then on: record button or stop and running
     * time. The first draw also repairs widgets that still show a recording that ended with the process.
     */
    fun followRecorder(context: Context) {
        val app = context.applicationContext
        scope.launch {
            // Also when the time gets a digit more (after an hour, after ten): it then needs more room or smaller digits.
            Recorder.state.map { Triple(it.active, it.paused, timeChars(it.elapsedMs)) }.distinctUntilChanged().collect {
                runCatching {
                    RecordWidgetProvider.updateAll(app)
                    ListWidgetProvider.updateHeaders(app)
                }
            }
        }
        scope.launch { runCatching { ListWidgetProvider.dayChanged(app) } }
    }

    /**
     * The theme or the colors of the app changed: widgets on "Custom" that have no colors of their own follow. Waits a moment,
     * so that they are not drawn for each color that is only tried out.
     */
    fun colorsChanged(context: Context) {
        val app = context.applicationContext
        recoloring?.cancel()
        recoloring = scope.launch {
            delay(RECOLOR_MS)
            updateAll(app)
            runCatching { ListWidgetProvider.rowsChanged(app) }
        }
    }

    private var recoloring: Job? = null
    private const val RECOLOR_MS = 400L

    /** Draws every widget again: its settings, the theme or the microphone permission may have changed. */
    fun updateAll(context: Context) {
        runCatching {
            RecordWidgetProvider.updateAll(context)
            ListWidgetProvider.updateAll(context)
        }
    }

    fun ids(context: Context, provider: Class<*>): IntArray =
        AppWidgetManager.getInstance(context)?.getAppWidgetIds(ComponentName(context, provider)) ?: IntArray(0)

    fun micAllowed(context: Context) =
        ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED

    private fun openApp(context: Context) = Intent(context, MainActivity::class.java)
        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)

    /**
     * What a tap on a record button does: start, or stop and save, in the background, without the app coming up. Android lets a
     * widget start the microphone service. As long as the microphone was never allowed, the tap opens the app instead, which asks.
     */
    fun recordIntent(context: Context): PendingIntent =
        if (micAllowed(context)) {
            PendingIntent.getForegroundService(
                context, 1, Intent(context, RecordingService::class.java).setAction(RecordingService.ACTION_TOGGLE),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
        } else {
            PendingIntent.getActivity(context, 2, recordInApp(context), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        }

    /** Opens the app and starts a recording there. */
    fun recordInApp(context: Context): Intent = openApp(context).putExtra(EXTRA_RECORD, true)

    /** Opens the app on its list. */
    fun appIntent(context: Context): PendingIntent =
        PendingIntent.getActivity(context, 3, openApp(context), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)

    /** Opens the app with the selection of audio files to add. */
    fun addAudioIntent(context: Context): PendingIntent =
        PendingIntent.getActivity(
            context, 5, openApp(context).putExtra(EXTRA_ADD_AUDIO, true), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )

    /** Opens the app on a note; each row of the list fills in which one ([noteFillIn]). */
    fun noteTemplate(context: Context): PendingIntent {
        val mutable = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
        return PendingIntent.getActivity(context, 4, openApp(context), mutable or PendingIntent.FLAG_UPDATE_CURRENT)
    }

    fun noteFillIn(key: String): Intent = Intent().putExtra(EXTRA_NOTE, key)

    /** The round record button with the microphone; [tint] as in [button]. */
    fun micButton(context: Context, views: RemoteViews, id: Int, color: ButtonColor, tint: Int?, sizeDp: Int, symbolDp: Int) {
        button(context, views, id, color, tint, sizeDp, symbolDp, ButtonArt.Sign.Mic, mic(color))
        views.setContentDescription(id, context.getString(R.string.start_recording))
    }

    /** The round stop button with the square. */
    fun stopButton(context: Context, views: RemoteViews, id: Int, color: ButtonColor, tint: Int?, sizeDp: Int, symbolDp: Int) {
        button(context, views, id, color, tint, sizeDp, symbolDp, ButtonArt.Sign.Stop, stopSquare(color))
        views.setContentDescription(id, context.getString(R.string.stop_recording))
    }

    /** A theme in colors has its primary color ([tint]) where the others have gold. Red stays red. */
    private fun button(
        context: Context, views: RemoteViews, id: Int, color: ButtonColor, tint: Int?, sizeDp: Int, symbolDp: Int, sign: ButtonArt.Sign, picture: Int,
    ) {
        val drawn = tint != null && !color.red
        views.setInt(id, "setBackgroundResource", if (drawn) 0 else disc(color))
        val pad = if (drawn) 0 else dp(context, (sizeDp - symbolDp) / 2)
        views.setViewPadding(id, pad, pad, pad, pad)
        if (drawn) views.setImageViewBitmap(id, ButtonArt.button(context, tint!!, color.dark, sizeDp, sign, symbolDp)) else symbol(views, id, picture)
    }

    /**
     * A symbol on a round button. The pictures carry their own colors (a gradient and an edge below). The color filter is
     * taken off: the first widgets had white pictures that the widget colored, and one that is only updated in part would
     * keep that color.
     */
    fun symbol(views: RemoteViews, id: Int, picture: Int) {
        views.setImageViewResource(id, picture)
        views.setInt(id, "setColorFilter", Color.TRANSPARENT)
    }

    fun mic(color: ButtonColor) = when (color) {
        ButtonColor.Gold -> R.drawable.ic_widget_mic_gold
        ButtonColor.Red -> R.drawable.ic_widget_mic_red
        ButtonColor.DarkGold -> R.drawable.ic_widget_mic_dark_gold
        ButtonColor.DarkRed -> R.drawable.ic_widget_mic_dark_red
    }

    fun stopSquare(color: ButtonColor) = when (color) {
        ButtonColor.Gold -> R.drawable.ic_widget_stop_gold
        ButtonColor.Red -> R.drawable.ic_widget_stop_red
        ButtonColor.DarkGold -> R.drawable.ic_widget_stop_dark_gold
        ButtonColor.DarkRed -> R.drawable.ic_widget_stop_dark_red
    }

    /**
     * The picture of a round button. Its disc is [DISC_MARGIN_DP] smaller on every side than the view that shows it: around
     * it lie a hairline ring and a shadow.
     */
    fun disc(color: ButtonColor) = when (color) {
        ButtonColor.Gold -> R.drawable.widget_disc_gold
        ButtonColor.Red -> R.drawable.widget_disc_red
        ButtonColor.DarkGold -> R.drawable.widget_disc_dark_gold
        ButtonColor.DarkRed -> R.drawable.widget_disc_dark_red
    }

    /** The color of the time on the stop button of the 1x1 widget: that of the symbols, without their gradient. */
    fun onButton(context: Context, color: ButtonColor) = context.getColor(
        when (color) {
            ButtonColor.Gold -> R.color.widget_on_gold
            ButtonColor.Red -> R.color.widget_on_red
            ButtonColor.DarkGold -> R.color.widget_gold_on_dark
            ButtonColor.DarkRed -> R.color.widget_red_on_dark
        },
    )

    const val DISC_MARGIN_DP = 4

    /** The picture of the list widget's background for the setting "Round corners". */
    fun panel(corners: Int) = if (corners < 0) R.drawable.widget_panel else PANELS[step(corners, LIST_CORNERS_MAX)]

    /** The picture of the tile for the setting "Round corners". */
    fun tile(corners: Int) = if (corners < 0) R.drawable.widget_tile else TILES[step(corners, TILE_CORNERS_MAX)]

    private fun step(corners: Int, max: Int) = (corners.coerceIn(0, max) + CORNERS_STEP / 2) / CORNERS_STEP

    private val PANELS = intArrayOf(
        R.drawable.widget_panel_r0, R.drawable.widget_panel_r4, R.drawable.widget_panel_r8, R.drawable.widget_panel_r12,
        R.drawable.widget_panel_r16, R.drawable.widget_panel_r20, R.drawable.widget_panel_r24, R.drawable.widget_panel_r28,
        R.drawable.widget_panel_r32,
    )
    private val TILES = intArrayOf(
        R.drawable.widget_tile_r0, R.drawable.widget_tile_r4, R.drawable.widget_tile_r8, R.drawable.widget_tile_r12,
        R.drawable.widget_tile_r16, R.drawable.widget_tile_r20, R.drawable.widget_tile_r24, R.drawable.widget_tile_r28,
        R.drawable.widget_tile_r32, R.drawable.widget_tile_r36, R.drawable.widget_tile_r40,
    )

    /**
     * The time of the running recording: the home screen counts it on by itself, nothing is redrawn every second. In the
     * layouts it has digits of one width (a monospace font), so that it does not twitch while it counts.
     */
    fun runningTime(views: RemoteViews, id: Int, state: RecorderState) {
        views.setChronometer(id, SystemClock.elapsedRealtime() - state.elapsedMs, null, state.active && !state.paused)
    }

    /** How many characters the running time has: 00:00, from an hour on 0:00:00, from ten hours on 00:00:00. */
    fun timeChars(elapsedMs: Long) = when {
        elapsedMs < 3_600_000L -> 5
        elapsedMs < 36_000_000L -> 7
        else -> 8
    }

    /**
     * The size of a running time that has little room (the 1x1 widget), in dp: [short] while it reads 00:00, [long] and
     * [longest] once it shows hours. The widgets are drawn again when the time gets longer.
     */
    fun timeSize(views: RemoteViews, id: Int, state: RecorderState, short: Float, long: Float, longest: Float) {
        val size = when (timeChars(state.elapsedMs)) { 5 -> short; 7 -> long; else -> longest }
        views.setTextViewTextSize(id, TypedValue.COMPLEX_UNIT_DIP, size)
    }

    /** 0 (nothing left of the background) to 255 (solid) for a transparency in percent. */
    fun alpha(transparency: Int) = 255 * (100 - transparency.coerceIn(0, 100)) / 100

    fun dp(context: Context, value: Int) = (value * context.resources.displayMetrics.density + 0.5f).toInt()
}
