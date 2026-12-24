package app.jotter.widget

import android.Manifest
import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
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
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/** What the record widget and the list widget share: what a tap does, the look of the record button, when they are redrawn. */
object Widgets {
    /** Extra of the intent that opens the app: the note (its file name without extension) to show. */
    const val EXTRA_NOTE = "app.jotter.widget.NOTE"

    /** Extra of the intent that opens the app: start a recording there (the microphone has to be allowed first). */
    const val EXTRA_RECORD = "app.jotter.widget.RECORD"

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

    /** Opens the app on a note; each row of the list fills in which one ([noteFillIn]). */
    fun noteTemplate(context: Context): PendingIntent {
        val mutable = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
        return PendingIntent.getActivity(context, 4, openApp(context), mutable or PendingIntent.FLAG_UPDATE_CURRENT)
    }

    fun noteFillIn(key: String): Intent = Intent().putExtra(EXTRA_NOTE, key)

    /** The round record button with the microphone, gold or red. */
    fun micButton(context: Context, views: RemoteViews, id: Int, color: ButtonColor) {
        val gold = color == ButtonColor.Gold
        views.setInt(id, "setBackgroundResource", if (gold) R.drawable.widget_button_gold else R.drawable.widget_button_red)
        views.setImageViewResource(id, R.drawable.ic_widget_mic)
        views.setInt(id, "setColorFilter", context.getColor(if (gold) R.color.widget_on_gold else R.color.widget_on_red))
        views.setContentDescription(id, context.getString(R.string.start_recording))
    }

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
