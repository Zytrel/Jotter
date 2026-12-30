package app.jotter.ui

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * The small round buttons beside the big one in the classic look (back / forward 5 s, discard and save a recording), as on the
 * watch: a curved disc with a fine rim, a soft shadow and a colored sign, warmer and sinking a little when pressed. The button
 * takes [size] + 4 dp.
 */
@Composable
internal fun SideButton(icon: ImageVector, description: String, size: Dp, enabled: Boolean, iconSize: Dp = 24.dp, onClick: () -> Unit) {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val press by animateFloatAsState(if (pressed) 0.92f else 1f, tween(90), label = "press")
    val color = Primary
    val disc = SideDiscColors
    Box(
        Modifier
            .size(size + 4.dp)
            .alpha(if (enabled) 1f else 0.38f)
            .clickable(interactionSource = interaction, indication = null, enabled = enabled, role = Role.Button, onClick = onClick)
            .semantics { contentDescription = description },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.fillMaxSize()) {
            val c = center
            val r = size.toPx() / 2 * press
            val below = c + Offset(0f, 2.dp.toPx())
            val soft = r + 4.dp.toPx()
            drawCircle(Brush.radialGradient(0f to disc.shadow, (r - 2.dp.toPx()) / soft to disc.shadow, 1f to Color.Transparent, center = below, radius = soft), soft, below)
            val warm = if (pressed) 0.1f else 0f
            drawCircle(Brush.verticalGradient(listOf(lerp(disc.high, color, warm), lerp(disc.low, color, warm)), c.y - r, c.y + r), r, c)
            drawCircle(color.copy(alpha = if (pressed) 0.9f else disc.rim), r - 0.5.dp.toPx(), c, style = Stroke(1.dp.toPx()))
        }
        Icon(icon, null, Modifier.size(iconSize * press), tint = disc.sign)
    }
}
