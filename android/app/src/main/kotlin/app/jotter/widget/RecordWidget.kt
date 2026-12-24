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
            val gold = options.color == ButtonColor.Gold
            val views = RemoteViews(context.packageName, if (tile) R.layout.widget_record_tile else R.layout.widget_record_button)
            val skin = WidgetSkin(context, options.theme)

            views.setViewVisibility(R.id.widget_button, if (state.active) View.GONE else View.VISIBLE)
            views.setViewVisibility(R.id.widget_running, if (state.active) View.VISIBLE else View.GONE)
            Widgets.micButton(context, views, R.id.widget_button, options.color)
            Widgets.runningTime(views, R.id.widget_time, state)

            // Sized to fit into the tile (64 dp across) and into the ring, also once the time shows hours.
            if (tile) Widgets.timeSize(views, R.id.widget_time, state, short = 18f, long = 14f, longest = 12f)
            else Widgets.timeSize(views, R.id.widget_time, state, short = 11f, long = 9f, longest = 8f)

            if (tile) {
                skin.tint(views, R.id.widget_bg) { it.bg }
                views.setInt(R.id.widget_bg, "setImageAlpha", Widgets.alpha(options.transparency))
                views.setViewVisibility(R.id.widget_feather, if (options.feather) View.VISIBLE else View.GONE)
                skin.tint(views, R.id.widget_feather) { it.gold }
                skin.text(views, R.id.widget_time) { it.ink }
                if (gold) skin.tint(views, R.id.widget_stop) { it.gold }
                else views.setInt(R.id.widget_stop, "setColorFilter", context.getColor(R.color.widget_red))
            } else {
                // On the dark button the colors are the same in light and dark.
                views.setInt(R.id.widget_running, "setBackgroundResource", if (gold) R.drawable.widget_ring_gold else R.drawable.widget_ring_red)
                views.setInt(R.id.widget_stop, "setColorFilter", context.getColor(if (gold) R.color.widget_gold_on_dark else R.color.widget_red))
                views.setTextColor(R.id.widget_time, context.getColor(R.color.widget_on_dark))
            }
            views.setContentDescription(R.id.widget_root, context.getString(if (state.active) R.string.stop_recording else R.string.start_recording))
            views.setOnClickPendingIntent(R.id.widget_root, Widgets.recordIntent(context))
            return views
        }
    }
}
