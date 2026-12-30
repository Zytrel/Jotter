package app.jotter.ui

import androidx.compose.animation.core.LinearOutSlowInEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.pulltorefresh.PullToRefreshState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.jotter.R

/**
 * Pull to refresh in Jotter's look: a disc with a microphone comes down with the finger, filling as it gets closer to
 * letting go, and sends rings outward while the refresh runs, like the record button.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MicRefreshIndicator(state: PullToRefreshState, refreshing: Boolean, modifier: Modifier = Modifier) {
    val color = PrimaryFill
    val wave = if (refreshing) {
        rememberInfiniteTransition(label = "refresh").animateFloat(0f, 1f, infiniteRepeatable(tween(1100, easing = LinearOutSlowInEasing)), label = "ring")
    } else null
    val description = stringResource(R.string.refresh)
    Box(
        modifier.size(64.dp).graphicsLayer {
            // Above the list's edge at rest; 80 dp down where letting go refreshes.
            val pull = if (refreshing) 1f else state.distanceFraction
            translationY = minOf(pull, 1.3f) * 80.dp.toPx() - size.height
            alpha = minOf(pull * 2f, 1f)
            clip = false
        },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.size(64.dp)) {
            val disc = 22.dp.toPx()
            val pull = minOf(state.distanceFraction, 1f)
            drawCircle(color, disc, alpha = if (refreshing) 1f else 0.45f + 0.55f * pull)
            val ring = wave?.value
            if (ring != null) drawCircle(color.copy(alpha = 0.6f * (1f - ring)), disc + 10.dp.toPx() * ring, style = Stroke(2.dp.toPx()))
            else drawArc(
                color, startAngle = -90f, sweepAngle = 360f * pull, useCenter = false, style = Stroke(2.dp.toPx()),
                topLeft = center - androidx.compose.ui.geometry.Offset(disc + 5.dp.toPx(), disc + 5.dp.toPx()),
                size = androidx.compose.ui.geometry.Size((disc + 5.dp.toPx()) * 2, (disc + 5.dp.toPx()) * 2),
            )
        }
        Icon(Icons.Filled.Mic, description.takeIf { refreshing }, Modifier.size(24.dp), tint = OnPrimaryFill)
    }
}
