package app.jotter.ui

import androidx.compose.animation.core.LinearOutSlowInEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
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
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.DrawStyle
import androidx.compose.ui.graphics.drawscope.Fill
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * The big round button (gold in the light and the dark theme), same look as on the watch: a soft gradient disc with a light rim and a drop shadow, a hairline ring
 * around it, sinking a little when pressed. In the modern look a plain square with round corners, like the buttons of a recording there.
 * [pulse] sends a ring outward in a slow loop (recording, playback). The ring and the shadow lie outside [size], so the button takes [size] + 12 dp.
 */
@Composable
fun BigButton(
    icon: ImageVector,
    description: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    size: Dp = 72.dp,
    pulse: Boolean = false,
    enabled: Boolean = true,
) {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val press by animateFloatAsState(if (pressed) 0.92f else 1f, tween(90), label = "press")
    // The infinite transition only exists while pulsing, so an idle button costs no frames.
    val wave = if (pulse) {
        rememberInfiniteTransition(label = "pulse").animateFloat(0f, 1f, infiniteRepeatable(tween(1800, easing = LinearOutSlowInEasing)), label = "wave")
    } else null
    Box(
        modifier
            .size(size + 12.dp)
            .alpha(if (enabled) 1f else 0.38f)
            .clickable(interactionSource = interaction, indication = null, enabled = enabled, role = Role.Button, onClick = onClick)
            .semantics { contentDescription = description },
        contentAlignment = Alignment.Center,
    ) {
        val color = Primary
        val fill = PrimaryFill
        val gradient = DiscGradient
        val rim = DiscRim
        val flat = ModernLook
        Canvas(Modifier.fillMaxSize()) {
            val c = center
            val r = size.toPx() / 2 * press
            val ring = r + 4.dp.toPx()
            if (flat) {
                wave?.value?.let { w -> square(color.copy(alpha = 0.5f * (1f - w)), ring + 2.dp.toPx() * w, r * 2 * SQUARE_CORNER + ring - r + 2.dp.toPx() * w, Stroke(2.dp.toPx() * (1f - w) + 0.5.dp.toPx())) }
                square(fill, r, r * 2 * SQUARE_CORNER)
                return@Canvas
            }
            drawCircle(color.copy(alpha = 0.35f), ring, c, style = Stroke(1.dp.toPx()))
            wave?.value?.let { w ->
                drawCircle(color.copy(alpha = 0.5f * (1f - w)), ring + 2.dp.toPx() * w, c, style = Stroke(2.dp.toPx() * (1f - w) + 0.5.dp.toPx()))
            }
            val shadow = c + Offset(0f, 3.dp.toPx())
            drawCircle(Brush.radialGradient(listOf(Color(0x66000000), Color.Transparent), shadow, r + 5.dp.toPx()), r + 5.dp.toPx(), shadow)
            drawCircle(Brush.verticalGradient(gradient, c.y - r, c.y + r), r, c)
            drawCircle(
                Brush.verticalGradient(listOf(rim.copy(alpha = 0.67f), rim.copy(alpha = 0f), Color(0x33000000)), c.y - r, c.y + r),
                r - 0.75.dp.toPx(),
                c,
                style = Stroke(1.5.dp.toPx()),
            )
        }
        Icon(icon, null, Modifier.size(size * 0.45f * press), tint = if (ModernLook) OnPrimaryFill else OnDisc)
    }
}

/** A square with round corners around the middle, reaching [r] to each side. */
private fun DrawScope.square(color: Color, r: Float, corner: Float, style: DrawStyle = Fill) =
    drawRoundRect(color, center - Offset(r, r), Size(2 * r, 2 * r), CornerRadius(corner), style)
