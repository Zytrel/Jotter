package app.jotter.wear

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RadialGradient
import android.graphics.Shader
import androidx.core.graphics.ColorUtils

/**
 * The buttons and the background of the tile in a look other than the watch's own: a tile cannot draw, it only shows pictures. The
 * same shapes as in the app (RoundButton, SideButton) and in the drawables record_disc, side_disc and side_disc_discard.
 */
internal class TileArt(private val look: WatchLook, private val density: Float) {
    private val colors = look.colors

    fun pictures(): Map<String, Bitmap> = mapOf(
        RecordTileService.BACKGROUND to background(),
        RecordTileService.DISC to if (look.modern) square(88, 38f, colors.primary, SQUARE_CORNER * 76) else disc(),
        RecordTileService.PAUSE_DISC to if (look.modern) square(88, 38f, colors.tonal, SQUARE_CORNER * 76) else disc(),
        RecordTileService.SIDE_DISC to if (look.modern) square(44, 18f, colors.tonal, SQUARE_CORNER * 36) else side(colors.primary, 0.4f),
        RecordTileService.SIDE_DISC_DISCARD to if (look.modern) square(44, 18f, colors.tonal, SQUARE_CORNER * 36) else side(colors.danger, 0.5f),
        RecordTileService.SAVE_DISC to if (look.modern) square(44, 18f, colors.primary, SQUARE_CORNER * 36) else side(colors.primary, 0.4f),
    )

    /** Fading to black at the rim. Smaller than the screen: it is stretched, and pictures travel to the tile as data. */
    private fun background(): Bitmap = Bitmap.createBitmap(BACKGROUND_PX, BACKGROUND_PX, Bitmap.Config.ARGB_8888).also {
        val middle = BACKGROUND_PX / 2f
        Canvas(it).drawPaint(Paint().apply {
            isDither = true
            shader = RadialGradient(middle, middle, middle, intArrayOf(colors.page, colors.page, Color.BLACK), floatArrayOf(0f, 0.55f, 1f), Shader.TileMode.CLAMP)
        })
    }

    private fun square(size: Int, r: Float, color: Int, corner: Float) = draw(size) { c ->
        drawRoundRect(c - r, c - r, c + r, c + r, corner, corner, paint(color))
    }

    /** The big button of "Classic": ring, shadow, disc and rim. */
    private fun disc() = draw(88) { c ->
        val r = 38f
        drawCircle(c, c, r + 4, stroke(1f).apply { color = alpha(colors.primary, 0.35f) })
        drawCircle(c, c + 3, r + 5, paint(Color.BLACK).apply {
            shader = RadialGradient(c, c + 3, r + 5, 0x66000000, Color.TRANSPARENT, Shader.TileMode.CLAMP)
        })
        drawCircle(c, c, r, paint(Color.BLACK).apply { shader = down(c, r, colors.primaryHigh, colors.primary, colors.primaryLow) })
        drawCircle(c, c, r - 0.75f, stroke(1.5f).apply {
            color = Color.BLACK
            shader = down(c, r, alpha(colors.primaryShine, 0.667f), alpha(colors.primaryShine, 0f), 0x33000000)
        })
    }

    /** A small button of "Classic": shadow, dark disc and fine rim. */
    private fun side(rim: Int, strength: Float) = draw(44) { c ->
        val r = 18f
        drawCircle(c, c + 2, r + 1.5f, paint(0x4D000000))
        drawCircle(c, c, r, paint(Color.BLACK).apply { shader = down(c, r, colors.buttonHigh, colors.buttonLow) })
        drawCircle(c, c, r - 0.5f, stroke(1f).apply { color = alpha(rim, strength) })
    }

    /** A picture of [size] dp; [content] draws in dp and gets the middle. */
    private fun draw(size: Int, content: Canvas.(Float) -> Unit): Bitmap {
        val px = (size * density).toInt()
        val picture = Bitmap.createBitmap(px, px, Bitmap.Config.ARGB_8888)
        Canvas(picture).apply { scale(px / size.toFloat(), px / size.toFloat()) }.content(size / 2f)
        return picture
    }

    private fun down(c: Float, r: Float, vararg shades: Int) = LinearGradient(0f, c - r, 0f, c + r, shades, null, Shader.TileMode.CLAMP)

    private fun paint(color: Int) = Paint(Paint.ANTI_ALIAS_FLAG).also { it.color = color }

    private fun stroke(width: Float) = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeWidth = width }

    private fun alpha(color: Int, share: Float) = ColorUtils.setAlphaComponent(color, (share * 255).toInt())

    private companion object {
        const val BACKGROUND_PX = 225
    }
}
