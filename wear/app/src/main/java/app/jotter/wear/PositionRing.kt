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
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlin.math.floor

/** How often the player is asked for its real position while the ring runs on by itself. */
private const val ASK_EVERY_MS = 200f

/**
 * How fast the ring runs, relative to real time, when it is [behindMs] behind the player (negative: ahead). It evens out a
 * difference within about a second and never runs backwards, so the correction is not visible as a jump.
 */
internal fun ringSpeed(behindMs: Float): Float = (1f + behindMs / 1000f).coerceIn(0f, 2f)

/** How long the ring takes to run out at the end of the playback. */
private const val RUN_OUT_MS = 1100

/** A piece of the ring: from [start] to the bright tip at [end] (whole numbers = top, 1 = once around), drawn with [alpha]. */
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

/** One round of the comet that shows that the audio is on its way from the phone, and how long that comet is (1 = once around). */
private const val ROUND_MS = 1600f
private const val COMET = 0.22f

/** How long that comet takes to appear, and to fade when the audio does not come. */
private const val COMET_FADE_MS = 300f

/**
 * The way of the comet, last seen as [from], to where the ring of the playback stands: its tip runs on to the top, at least a
 * quarter of a round, so that it can slow down softly. Its tail is drawn in meanwhile until it is just the ring.
 */
internal class Landing(private val from: RingArc) {
    private val top = floor(from.end) + if (from.end - floor(from.end) > 0.75f) 2f else 1f
    private val way = top - from.end

    /** Longer for a longer way, so that the tip never seems to hurry. */
    val durationMs = 700f + 700f * way

    /** Where the comet is at [time] (0 to 1) while the ring stands at [part] of a round. It leaves with the speed it had. */
    fun at(time: Float, part: Float): RingArc {
        val t = time.coerceIn(0f, 1f)
        val eased = t * t * (3f - 2f * t)
        val end = from.end + (way + part) * eased + durationMs / ROUND_MS * t * (1f - t) * (1f - t)
        val length = from.end - from.start
        return RingArc(end - (length + (part - length) * eased), end, from.alpha + (1f - from.alpha) * eased)
    }
}

/** What the ring shows. Read it while drawing only, so that a frame costs one redraw of the ring and nothing else. */
@Stable
class RingState internal constructor(positionMs: Long) {
    /** The position in milliseconds. */
    internal var position by mutableFloatStateOf(positionMs.toFloat())

    /** The ring of the playback that ended, on its way out; apart from [position], so that a new start need not wait for it. */
    internal var leaving by mutableStateOf<RingArc?>(null)

    /** While the audio is on its way and until the ring has taken over: the comet, shown instead of the [position]. */
    internal var comet by mutableStateOf<RingArc?>(null)
}

/**
 * The ring for a recording of [durationMs]. The player reports its position only in steps; the ring moves on with every frame
 * in between. While [fetching] the audio from the phone a comet goes round instead; once the audio is here ([hasAudio]) it runs
 * into the ring of the playback, which does not wait for it.
 */
@Composable
fun rememberRing(player: NotePlayer, durationMs: Long, fetching: Boolean, hasAudio: Boolean): RingState {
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
            if (ring.comet != null) return@LaunchedEffect   // over before the comet was there: that one fades instead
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
    val length by rememberUpdatedState(durationMs.coerceAtLeast(1L))
    LaunchedEffect(player, fetching) {
        var last = withFrameNanos { it }
        suspend fun passedMs(): Float {
            val now = withFrameNanos { it }
            return ((now - last) / 1_000_000f).also { last = now }
        }
        if (fetching) {
            // It grows out of the top, or goes on from where one is still fading.
            var comet = ring.comet ?: RingArc(0f, 0f, 0f)
            while (true) {
                val passed = passedMs()
                val end = comet.end + passed / ROUND_MS
                comet = RingArc(maxOf(comet.start, end - COMET), end, (comet.alpha + passed / COMET_FADE_MS).coerceAtMost(1f))
                ring.comet = comet
            }
        }
        var comet = ring.comet ?: return@LaunchedEffect
        var speed = 1f / ROUND_MS
        if (hasAudio) {
            val landing = Landing(comet)
            var time = 0f
            var part = 0f
            while (time < 1f) {
                time += passedMs() / landing.durationMs
                part = maxOf(part, (ring.position / length).coerceIn(0f, 1f))
                comet = landing.at(time, part)
                ring.comet = comet
            }
            speed = 0f
        }
        // No audio, or no playback to run into: it fades.
        while (comet.alpha > 0f && (!hasAudio || ring.position <= 0f)) {
            val passed = passedMs()
            comet = RingArc(comet.start + passed * speed, comet.end + passed * speed, (comet.alpha - passed / COMET_FADE_MS).coerceAtLeast(0f))
            ring.comet = comet
        }
        ring.comet = null
    }
    return ring
}
