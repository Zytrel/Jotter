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
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

private val GoldHigh = Color(0xFFF0CB7A)
private val GoldMid = Color(0xFFE0B050)
private val GoldLow = Color(0xFFC4903A)
private val OnGold = Color(0xFF1B1D20)

/**
 * The big gold button, same look as on the watch: a soft gradient disc with a light rim and a drop shadow, a hairline ring
 * around it, sinking a little when pressed. In the modern look a plain gold disc. [pulse] sends a ring outward in a slow loop (recording, playback). The ring and the shadow
 * lie outside [size], so the button takes [size] + 12 dp.
 */
@Composable
fun GoldButton(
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
        val gold = Gold
        val flat = ModernLook
        Canvas(Modifier.fillMaxSize()) {
            val c = center
            val r = size.toPx() / 2 * press
            val ring = r + 4.dp.toPx()
            if (!flat) drawCircle(gold.copy(alpha = 0.35f), ring, c, style = Stroke(1.dp.toPx()))
            wave?.value?.let { w ->
                drawCircle(gold.copy(alpha = 0.5f * (1f - w)), ring + 2.dp.toPx() * w, c, style = Stroke(2.dp.toPx() * (1f - w) + 0.5.dp.toPx()))
            }
            if (flat) {
                drawCircle(gold, r, c)
                return@Canvas
            }
            val shadow = c + Offset(0f, 3.dp.toPx())
            drawCircle(Brush.radialGradient(listOf(Color(0x66000000), Color.Transparent), shadow, r + 5.dp.toPx()), r + 5.dp.toPx(), shadow)
            drawCircle(Brush.verticalGradient(listOf(GoldHigh, GoldMid, GoldLow), c.y - r, c.y + r), r, c)
            drawCircle(
                Brush.verticalGradient(listOf(Color(0xAAFFF0C8), Color(0x00FFF0C8), Color(0x33000000)), c.y - r, c.y + r),
                r - 0.75.dp.toPx(),
                c,
                style = Stroke(1.5.dp.toPx()),
            )
        }
        Icon(icon, null, Modifier.size(size * 0.45f * press), tint = OnGold)
    }
}
