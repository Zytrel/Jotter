package app.jotter.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.Dp
import app.jotter.R
import app.jotter.core.FeatherShades

/** The Jotter feather of the logo, in its gradient, with the second color of the theme. */
@Composable
fun Feather(size: Dp, modifier: Modifier = Modifier) {
    val shades = FeatherShades.of(Secondary.toArgb(), MaterialTheme.colorScheme.background.toArgb())
    val brush = Brush.verticalGradient(*Array(shades.size) { FeatherShades.STOPS[it] to Color(shades[it]) })
    Image(
        painterResource(R.drawable.ic_feather), null,
        modifier.size(size)
            // A layer of its own: the gradient only replaces the color of the feather, not of what is behind it.
            .graphicsLayer(compositingStrategy = CompositingStrategy.Offscreen)
            .drawWithContent {
                drawContent()
                drawRect(brush, blendMode = BlendMode.SrcIn)
            },
    )
}
