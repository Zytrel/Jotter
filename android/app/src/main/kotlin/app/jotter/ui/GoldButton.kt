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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

private val OnGold = Color(0xFF1B1D20)

/**
 * The big round gold button, sinking a little when pressed. [pulse] sends a ring outward in a slow loop (recording,
 * playback). The ring lies outside [size], so the button takes [size] + 12 dp.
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
        Canvas(Modifier.fillMaxSize()) {
            val c = center
            val r = size.toPx() / 2 * press
            val ring = r + 4.dp.toPx()
            wave?.value?.let { w ->
                drawCircle(gold.copy(alpha = 0.5f * (1f - w)), ring + 2.dp.toPx() * w, c, style = Stroke(2.dp.toPx() * (1f - w) + 0.5.dp.toPx()))
            }
            drawCircle(gold, r, c)
        }
        Icon(icon, null, Modifier.size(size * 0.45f * press), tint = OnGold)
    }
}
