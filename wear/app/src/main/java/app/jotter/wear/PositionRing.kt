package app.jotter.wear

import androidx.compose.animation.core.animate
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.FloatState
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos

/** How often the player is asked for its real position while the ring runs on by itself. */
private const val ASK_EVERY_MS = 200f

/**
 * How fast the ring runs, relative to real time, when it is [behindMs] behind the player (negative: ahead). It evens out a
 * difference within about a second and never runs backwards, so the correction is not visible as a jump.
 */
internal fun ringSpeed(behindMs: Float): Float = (1f + behindMs / 1000f).coerceIn(0f, 2f)

/**
 * The position for the ring in milliseconds. The player reports its position only in steps; the ring moves on with every frame
 * in between. Read it while drawing only, so that a frame costs one redraw of the ring and nothing else.
 */
@Composable
fun rememberRingPosition(player: NotePlayer): FloatState {
    val ring = remember(player) { mutableFloatStateOf(player.positionMs.toFloat()) }
    LaunchedEffect(player, player.playing) {
        if (!player.playing) {
            // Paused, or back to the start at the end.
            animate(ring.floatValue, player.positionMs.toFloat(), animationSpec = tween(200)) { value, _ -> ring.floatValue = value }
            return@LaunchedEffect
        }
        var last = withFrameNanos { it }
        var speed = 1f
        var sinceAsked = ASK_EVERY_MS
        while (true) {
            val now = withFrameNanos { it }
            val passed = (now - last) / 1_000_000f
            last = now
            sinceAsked += passed
            ring.floatValue += passed * speed
            if (sinceAsked >= ASK_EVERY_MS) {
                sinceAsked = 0f
                player.update()
                speed = ringSpeed(player.positionMs - ring.floatValue)
            }
        }
    }
    return ring
}
