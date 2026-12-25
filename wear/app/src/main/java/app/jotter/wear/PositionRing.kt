package app.jotter.wear

import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.LinearOutSlowInEasing
import androidx.compose.animation.core.animate
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/** How often the player is asked for its real position while the ring runs on by itself. */
private const val ASK_EVERY_MS = 200f

/**
 * How fast the ring runs, relative to real time, when it is [behindMs] behind the player (negative: ahead). It evens out a
 * difference within about a second and never runs backwards, so the correction is not visible as a jump.
 */
internal fun ringSpeed(behindMs: Float): Float = (1f + behindMs / 1000f).coerceIn(0f, 2f)

/** How long the ring takes to run out at the end of the playback. */
private const val RUN_OUT_MS = 1100

/** A piece of the ring: from [start] to the bright tip at [end] (0 = top, 1 = once around), drawn with [alpha]. */
internal data class RingArc(val start: Float, val end: Float, val alpha: Float)

/**
 * The ring running out, [time] going evenly from 0 to 1: the tip covers what is left from [from] to [to], the tail follows it
 * and is drawn into it, and what remains fades away. Everything moves forwards only.
 */
internal fun runningOut(from: Float, to: Float, time: Float): RingArc {
    val end = from + (to - from) * LinearOutSlowInEasing.transform((time / 0.4f).coerceIn(0f, 1f))
    val start = end * FastOutSlowInEasing.transform(time.coerceIn(0f, 1f))
    val alpha = 1f - FastOutSlowInEasing.transform(((time - 0.45f) / 0.55f).coerceIn(0f, 1f))
    return RingArc(start, end, alpha)
}

/** What the ring shows. Read it while drawing only, so that a frame costs one redraw of the ring and nothing else. */
@Stable
class RingState internal constructor(positionMs: Long) {
    /** The position in milliseconds. */
    internal var position by mutableFloatStateOf(positionMs.toFloat())

    /** The ring of the playback that ended, on its way out; apart from [position], so that a new start need not wait for it. */
    internal var leaving by mutableStateOf<RingArc?>(null)
}

/**
 * The ring for a recording of [durationMs]. The player reports its position only in steps; the ring moves on with every frame
 * in between.
 */
@Composable
fun rememberRing(player: NotePlayer, durationMs: Long): RingState {
    val ring = remember(player) { RingState(player.positionMs) }
    val scope = rememberCoroutineScope()
    val runOut = remember(player) { arrayOfNulls<Job>(1) }
    LaunchedEffect(player, player.playing) {
        if (!player.playing) {
            if (player.positionMs > 0L || ring.position <= 0f) {
                // Paused.
                animate(ring.position, player.positionMs.toFloat(), animationSpec = tween(200)) { value, _ -> ring.position = value }
                return@LaunchedEffect
            }
            // Back to the start: the ring runs out. In a scope of its own, so that playing again does not cut it off.
            val from = (ring.position / durationMs.coerceAtLeast(1L)).coerceIn(0f, 1f)
            val to = if (player.finished) 1f else from
            ring.position = 0f
            ring.leaving = runningOut(from, to, 0f)
            runOut[0]?.cancel()
            runOut[0] = scope.launch {
                animate(0f, 1f, animationSpec = tween(RUN_OUT_MS, easing = LinearEasing)) { time, _ -> ring.leaving = runningOut(from, to, time) }
                ring.leaving = null
            }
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
            ring.position += passed * speed
            if (sinceAsked >= ASK_EVERY_MS) {
                sinceAsked = 0f
                player.update()
                speed = ringSpeed(player.positionMs - ring.position)
            }
        }
    }
    return ring
}
