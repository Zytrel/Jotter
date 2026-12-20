package app.jotter.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.unit.dp

// The desktop app's cloud and refresh symbols (Jotter.App/MainWindow.xaml), same path data, drawn in its 14-unit-high box.

private const val UNITS = 14f
private val cloudPath: Path = PathParser()
    .parsePathString("M3,10.5 C0.2,10.5 -0.2,6.7 2.1,6 C2.1,4.7 3.2,4 4.4,4.3 C6.1,1.1 10.2,2.7 9.7,6.1 C12.3,6.9 11.6,10.5 9,10.5 Z")
    .toPath()
private val refreshPath: Path = PathParser().parsePathString("M8.5,7.8 A3.6,3.6 0 1 1 8.2,5.35 M8.2,3 V5.35 H5.85").toPath()

/** Scales the 14-unit desktop drawing to the canvas and centres the point ([cx], [cy]) of it. */
private inline fun DrawScope.inDesktopUnits(cx: Float, cy: Float, block: DrawScope.() -> Unit) {
    val unit = size.height / UNITS
    withTransform({
        translate(size.width / 2 - cx * unit, size.height / 2 - cy * unit)
        scale(unit, unit, pivot = Offset.Zero)
    }) { block() }
}

/**
 * Outlined cloud; with [alert] it is red and crossed out (the line has a halo in [background] so it stands off the outline).
 * [pulse] > 0 draws an outline in [accent] over it with that opacity (the sync animation).
 */
@Composable
fun CloudGlyph(
    alert: Boolean,
    color: Color,
    danger: Color,
    background: Color,
    modifier: Modifier = Modifier.size(24.dp),
    accent: Color = Color.Unspecified,
    pulse: () -> Float = { 0f },
) {
    Canvas(modifier) {
        inDesktopUnits(6f, 7f) {
            drawPath(cloudPath, if (alert) danger else color, style = Stroke(1.25f, join = StrokeJoin.Round))
            val alpha = pulse()
            if (alpha > 0f) drawPath(cloudPath, accent, alpha = alpha, style = Stroke(1.35f, join = StrokeJoin.Round))
            if (alert) {
                val from = Offset(1.5f, 2.5f)
                val to = Offset(10.5f, 11.5f)
                drawLine(background, from, to, strokeWidth = 3.2f, cap = StrokeCap.Round)
                drawLine(danger, from, to, strokeWidth = 1.35f, cap = StrokeCap.Round)
            }
        }
    }
}

/** Circular arrow, turned by [rotation] degrees around its centre. */
@Composable
fun RefreshGlyph(rotation: Float, color: Color, modifier: Modifier = Modifier.size(24.dp)) {
    Canvas(modifier) {
        inDesktopUnits(5f, 7f) {
            rotate(rotation, pivot = Offset(5f, 7f)) {
                drawPath(refreshPath, color, style = Stroke(1.15f, cap = StrokeCap.Round, join = StrokeJoin.Round))
            }
        }
    }
}
