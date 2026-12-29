package app.jotter.widget

import android.app.Activity
import android.appwidget.AppWidgetHost
import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.util.Log
import android.util.SizeF
import android.widget.FrameLayout

/** Temporary: a home screen with list widgets in given sizes, for pictures. */
class ShotsActivity : Activity() {
    private lateinit var host: AppWidgetHost

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        host = AppWidgetHost(this, 77)
        host.deleteHost()
        val manager = AppWidgetManager.getInstance(this)
        val root = FrameLayout(this)
        root.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(0xFF4B6A7A.toInt(), 0xFF8A6B52.toInt()))
        val d = resources.displayMetrics.density
        // "x,y,width,height,filters,add,theme,layout;…"
        for (spec in intent.getStringExtra("widgets").orEmpty().split(";")) {
            val v = spec.split(",")
            val (x, y, w, h) = v.take(4).map { it.toInt() }
            val id = host.allocateAppWidgetId()
            val ok = manager.bindAppWidgetIdIfAllowed(id, ComponentName(this, ListWidgetProvider::class.java))
            Log.i("SHOTS", "widget $id bound=$ok $spec")
            WidgetStore(this).save(id, ListWidgetOptions(filters = v[4] == "1", addAudio = v[5] == "1", theme = WidgetTheme.fromId(v[6]), layout = app.jotter.core.WidgetLayout.fromId(v[7])))
            val view = host.createView(this, id, manager.getAppWidgetInfo(id))
            view.setPadding(0, 0, 0, 0)
            root.addView(view, FrameLayout.LayoutParams((w * d).toInt(), (h * d).toInt()).apply { leftMargin = (x * d).toInt(); topMargin = (y * d).toInt() })
            view.updateAppWidgetSize(Bundle(), listOf(SizeF(w.toFloat(), h.toFloat())))
        }
        setContentView(root)
        host.startListening()
        root.postDelayed({ ListWidgetProvider.updateAll(this); ListWidgetProvider.rowsChanged(this) }, 2500)
    }
}
