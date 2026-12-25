package app.jotter.ui

import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.graphicsLayer
import app.jotter.core.WaveFade

/**
 * The soft shading of a waveform: what is drawn after this stays fully visible in the middle and fades towards transparent
 * above and below, like in the Windows app. [used] is the part of the height the tallest bars reach.
 *
 * The bars are drawn as before into a layer of their own, and one gradient over the whole layer takes the edges away. Its
 * brush is built once per size, so a frame of an animation costs one more rectangle and nothing per bar.
 */
fun Modifier.waveFade(used: Float = 1f): Modifier = this
    .graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }
    .drawWithCache {
        val inset = size.height * (1 - used) / 2
        val stops = WaveFade.stops.map { (position, opacity) -> position to Color.Black.copy(alpha = opacity) }.toTypedArray()
        val fade = Brush.verticalGradient(*stops, startY = inset, endY = size.height - inset)
        onDrawWithContent {
            drawContent()
            drawRect(fade, blendMode = BlendMode.DstIn)
        }
    }
