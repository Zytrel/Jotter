package app.jotter.widget

import android.app.Activity
import android.appwidget.AppWidgetHost
import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.util.Log
import android.util.SizeF
import android.widget.FrameLayout

/** Temporary: a home screen with widgets in given sizes, for pictures. */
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
        // "list|tile|button,x,y,width,height,theme,button color,p/s/b in hex or -,transparency;…"; a "b" alone: from before the widget had all three colors
        for (spec in intent.getStringExtra("widgets").orEmpty().split(";")) {
            val v = spec.split(",")
            val (x, y, w, h) = v.subList(1, 5).map { it.toInt() }
            val list = v[0] == "list"
            val id = host.allocateAppWidgetId()
            val ok = manager.bindAppWidgetIdIfAllowed(id, ComponentName(this, if (list) ListWidgetProvider::class.java else RecordWidgetProvider::class.java))
            Log.i("SHOTS", "widget $id bound=$ok $spec")
            val own = v[7].takeIf { it.length == 20 }?.split("/")?.map { it.toLong(16).toInt() or (0xFF shl 24) }?.let { app.jotter.core.AppColors(it[0], it[1], it[2]) }
            val color = ButtonColor.fromId(v[6])
            val see = v[8].toInt()
            val theme = WidgetTheme.fromId(v[5])
            if (list) WidgetStore(this).save(id, ListWidgetOptions(filters = w > 250, color = color, stop = color, theme = theme, own = own, transparency = see))
            else WidgetStore(this).save(id, RecordWidgetOptions(shape = WidgetShape.fromId(v[0]), color = color, stop = color, theme = theme, own = own, transparency = see))
            if (v[7].length == 6) getSharedPreferences("jotter_widgets", Context.MODE_PRIVATE).edit().remove("$id.own").putInt("$id.background", v[7].toInt(16) or (0xFF shl 24)).commit()
            val view = host.createView(this, id, manager.getAppWidgetInfo(id))
            view.setPadding(0, 0, 0, 0)
            root.addView(view, FrameLayout.LayoutParams((w * d).toInt(), (h * d).toInt()).apply { leftMargin = (x * d).toInt(); topMargin = (y * d).toInt() })
            view.updateAppWidgetSize(Bundle(), listOf(SizeF(w.toFloat(), h.toFloat())))
        }
        setContentView(root)
        host.startListening()
        root.postDelayed({ Widgets.updateAll(this); ListWidgetProvider.rowsChanged(this) }, 2500)
    }
}
