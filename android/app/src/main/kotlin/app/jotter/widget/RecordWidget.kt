package app.jotter.widget

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.view.View
import android.widget.RemoteViews
import app.jotter.R
import app.jotter.audio.Recorder
import app.jotter.audio.RecorderState

/**
 * The 1x1 widget that records: a tap starts a recording in the background, the widget then shows the stop square and the
 * running time, and the next tap stops and saves. Pause and discard stay in the notification and in the app.
 */
class RecordWidgetProvider : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ids.forEach { update(context, manager, it) }
    }

    override fun onDeleted(context: Context, ids: IntArray) {
        val store = WidgetStore(context)
        ids.forEach(store::forget)
    }

    companion object {
        fun updateAll(context: Context) {
            val ids = Widgets.ids(context, RecordWidgetProvider::class.java)
            if (ids.isEmpty()) return
            val manager = AppWidgetManager.getInstance(context)
            ids.forEach { update(context, manager, it) }
        }

        fun update(context: Context, manager: AppWidgetManager, id: Int) {
            manager.updateAppWidget(id, views(context, WidgetStore(context).record(id), Recorder.state.value))
        }

        /** The widget as its settings and the recorder make it look. Also drawn as the preview on the settings screen. */
        fun views(context: Context, options: RecordWidgetOptions, state: RecorderState): RemoteViews {
            val tile = options.shape == WidgetShape.Tile
            val views = RemoteViews(context.packageName, if (tile) R.layout.widget_record_tile else R.layout.widget_record_button)
            val skin = WidgetSkin(context, options.theme, options.own)

            views.setViewVisibility(R.id.widget_button, if (state.active) View.GONE else View.VISIBLE)
            views.setViewVisibility(R.id.widget_running, if (state.active) View.VISIBLE else View.GONE)
            Widgets.micButton(context, views, R.id.widget_button, options.color, skin.button, sizeDp = if (tile) 48 else 62, symbolDp = if (tile) 20 else 26)

            if (tile) {
                views.setImageViewResource(android.R.id.background, Widgets.tile(options.corners))
                skin.tint(views, android.R.id.background) { it.bg }
                views.setInt(android.R.id.background, "setImageAlpha", Widgets.alpha(options.transparency))
                // While a recording runs the feather makes room: the time and the stop button fill the tile. A round
                // tile has no corner for it.
                val feather = options.feather && !state.active && !options.round
                views.setViewVisibility(R.id.widget_feather, if (feather) View.VISIBLE else View.GONE)
                // The quill alone: the line it writes would run into the button, or leave room for a tiny feather only.
                skin.feather(views, R.id.widget_feather, R.drawable.ic_quill, sizeDp = 24)
                // The time on top, sized to fit into the tile (64 dp across) also once it shows hours; the stop button below.
                Widgets.runningTime(views, R.id.widget_time, state)
                Widgets.timeSize(views, R.id.widget_time, state, short = 18f, long = 14f, longest = 12f)
                skin.text(views, R.id.widget_time) { it.ink }
                Widgets.stopButton(context, views, R.id.widget_stop, options.stop, skin.button, sizeDp = 34, symbolDp = 10)
            } else {
                // The stop button with the square and the time on it. On the gold and the red disc the time is bold, on
                // the dark ones it has the color of the rim; a button's colors are the same in light and dark.
                val tint = skin.button.takeIf { !options.stop.red }
                val dark = options.stop.dark
                views.setInt(R.id.widget_running, "setBackgroundResource", if (tint == null) Widgets.disc(options.stop) else 0)
                views.setViewVisibility(R.id.widget_running_disc, if (tint != null && state.active) View.VISIBLE else View.GONE)
                if (tint == null) Widgets.symbol(views, R.id.widget_stop, Widgets.stopSquare(options.stop))
                else {
                    views.setImageViewBitmap(R.id.widget_running_disc, ButtonArt.button(context, tint, dark, sizeDp = 62, sign = null, signDp = 0))
                    views.setImageViewBitmap(R.id.widget_stop, ButtonArt.sign(context, ButtonArt.Sign.Stop, tint, dark, signDp = 12))
                }
                val time = if (options.stop.dark) R.id.widget_time else R.id.widget_time_bold
                views.setViewVisibility(R.id.widget_time, if (options.stop.dark) View.VISIBLE else View.GONE)
                views.setViewVisibility(R.id.widget_time_bold, if (options.stop.dark) View.GONE else View.VISIBLE)
                Widgets.runningTime(views, time, state)
                Widgets.timeSize(views, time, state, short = 11f, long = 9f, longest = 8f)
                views.setTextColor(time, if (tint != null) ButtonArt.ink(tint, dark) else Widgets.onButton(context, options.stop))
            }
            views.setContentDescription(R.id.widget_root, context.getString(if (state.active) R.string.stop_recording else R.string.start_recording))
            views.setOnClickPendingIntent(R.id.widget_root, Widgets.recordIntent(context))
            return views
        }
    }
}
