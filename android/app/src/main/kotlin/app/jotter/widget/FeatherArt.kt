package app.jotter.widget

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.PorterDuff
import android.graphics.PorterDuffXfermode
import android.graphics.Shader
import app.jotter.R
import app.jotter.core.FeatherShades

/** The Jotter feather for a widget, in the gradient of the logo: a home screen can only give a picture one flat color. */
object FeatherArt {
    /** The feather in the shades of [accent] that show on [background], [sizeDp] across. */
    fun feather(context: Context, accent: Int, background: Int, sizeDp: Int): Bitmap {
        val size = Widgets.dp(context, sizeDp)
        val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        context.getDrawable(R.drawable.ic_feather)!!.apply { setBounds(0, 0, size, size) }.draw(canvas)
        val paint = Paint()
        paint.shader = LinearGradient(0f, 0f, 0f, size.toFloat(), FeatherShades.of(accent, background), FeatherShades.STOPS, Shader.TileMode.CLAMP)
        paint.xfermode = PorterDuffXfermode(PorterDuff.Mode.SRC_IN)
        canvas.drawPaint(paint)
        return bitmap
    }
}
