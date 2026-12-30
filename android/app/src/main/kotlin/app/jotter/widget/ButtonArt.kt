package app.jotter.widget

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RadialGradient
import android.graphics.Shader
import androidx.core.graphics.PathParser
import app.jotter.core.ColorShades
import app.jotter.core.WidgetColors

/**
 * The round buttons of the widgets in any color. Gold and red have pictures of their own (widget_disc_*, ic_widget_mic_*,
 * ic_widget_stop_*); these are drawn like them, since a home screen can only give a picture one flat color.
 */
object ButtonArt {
    enum class Sign(val path: String) {
        /** Material icon "mic" (Apache License 2.0). */
        Mic("M12,14c1.66,0 3,-1.34 3,-3V5c0,-1.66 -1.34,-3 -3,-3S9,3.34 9,5v6c0,1.66 1.34,3 3,3zM17.3,11c0,3 -2.54,5.1 -5.3,5.1S6.7,14 6.7,11H5c0,3.41 2.72,6.23 6,6.72V21h2v-3.28c3.28,-0.48 6,-3.3 6,-6.72h-1.7z"),
        Stop("M6.6,0.5h10.8a5.6,5.6 0 0 1 5.6,5.6v10.8a5.6,5.6 0 0 1 -5.6,5.6h-10.8a5.6,5.6 0 0 1 -5.6,-5.6v-10.8a5.6,5.6 0 0 1 5.6,-5.6z"),
    }

    /** The disc with the ring and the shadow around it, [sizeDp] across, and in its middle the [sign] if there is one. */
    fun button(context: Context, color: Int, dark: Boolean, sizeDp: Int, sign: Sign?, signDp: Int): Bitmap {
        val u = context.resources.displayMetrics.density
        val size = (sizeDp * u).toInt()
        val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val c = size / 2f
        val r = c - Widgets.DISC_MARGIN_DP * u
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        val shades = shades(if (dark) onDark(color) else color)

        fun ring(radius: Float, width: Float, argb: Int) {
            paint.shader = null; paint.style = Paint.Style.STROKE; paint.strokeWidth = width * u; paint.color = argb
            canvas.drawCircle(c, c, radius - width * u / 2, paint)
            paint.style = Paint.Style.FILL; paint.color = BLACK
        }
        fun disc(radius: Float, vararg colors: Int) {
            paint.shader = LinearGradient(0f, c - radius, 0f, c + radius, colors, null, Shader.TileMode.CLAMP)
            canvas.drawCircle(c, c, radius, paint)
            paint.shader = null
        }
        ring(c, 0.8f, alpha(shades[1], 0x61))
        val shadow = c - 2 * u
        paint.shader = RadialGradient(c, c + 2.5f * u, shadow, intArrayOf(alpha(BLACK, 0x73), alpha(BLACK, 0x73), 0), floatArrayOf(0f, 0.5f, 1f), Shader.TileMode.CLAMP)
        canvas.drawCircle(c, c + 2.5f * u, shadow, paint)
        paint.shader = null
        disc(r, *shades)
        if (dark) disc(r - 1.4f * u, DARK_HIGH, DARK_LOW) else ring(r, 1f, alpha(WHITE, 0x4D))
        if (sign != null) {
            canvas.translate(c - signDp * u / 2, c - signDp * u / 2)
            sign(canvas, sign, color, dark, signDp * u)
        }
        return bitmap
    }

    /** The stop square alone, for the button that has the running time below it. */
    fun sign(context: Context, sign: Sign, color: Int, dark: Boolean, signDp: Int): Bitmap {
        val size = Widgets.dp(context, signDp)
        return Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888).also { sign(Canvas(it), sign, color, dark, size.toFloat()) }
    }

    /** What is written on the button, without the gradient of the signs. */
    fun ink(color: Int, dark: Boolean) = if (dark) onDark(color) else ColorShades.ink(color)

    private fun sign(canvas: Canvas, sign: Sign, color: Int, dark: Boolean, size: Float) {
        val path = PathParser.createPathFromPathData(sign.path)
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        canvas.save()
        canvas.scale(size / 24, size / 24)
        val white = !dark && ColorShades.ink(color) == WHITE
        // As if pressed into the disc: a light edge below a dark sign, a shadow below a light one.
        paint.color = if (dark || white) alpha(BLACK, if (dark) 0x8C else 0x55) else alpha(WidgetColors.mix(color, WHITE, 0.75), 0x99)
        canvas.translate(0f, 0.7f)
        canvas.drawPath(path, paint)
        canvas.translate(0f, -0.7f)
        paint.color = BLACK
        val colors = if (dark) shades(onDark(color)) else if (white) intArrayOf(WHITE, WHITE, 0xFFE4E5E8.toInt()) else INK
        paint.shader = LinearGradient(0f, 1f, 0f, 22f, colors, null, Shader.TileMode.CLAMP)
        canvas.drawPath(path, paint)
        canvas.restore()
    }

    /** Top, middle and bottom of an area of [color], as the round button of the app has them. */
    private fun shades(color: Int) = intArrayOf(WidgetColors.mix(color, WHITE, 0.24), WidgetColors.opaque(color), WidgetColors.mix(color, BLACK, 0.14))

    private fun onDark(color: Int) = ColorShades.visible(color, listOf(DARK_HIGH, DARK_LOW), ColorShades.TEXT_CONTRAST)

    private fun alpha(color: Int, alpha: Int) = (color and 0xFFFFFF) or (alpha shl 24)

    private const val WHITE = 0xFFFFFFFF.toInt()
    private const val BLACK = 0xFF000000.toInt()
    private const val DARK_HIGH = 0xFF34373C.toInt()
    private const val DARK_LOW = 0xFF191B1E.toInt()
    private val INK = intArrayOf(0xFF5A5D64.toInt(), 0xFF1B1D20.toInt(), 0xFF060708.toInt())
}
