package app.jotter.core

import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.sqrt

/**
 * The movement and the heights of the waveform of a running recording (the same numbers as in the Windows app). The bars
 * run to the left at an even pace although the levels come in small jerks, and like in the player the loudest bar in sight
 * fills the height: quiet speech shows clearly, and the scale follows softly when it gets louder or quieter.
 */
class LiveWave {
    /** How many levels have run in from the right, with the part of the one that is just coming. */
    var position = 0.0
        private set

    /** The level that fills the height. */
    var scale = QUIET_SCALE
        private set

    /**
     * Moves on by [seconds]. [count] levels were measured since the start, the last of them are [levels], and [bars] are in
     * sight. False once everything stands still.
     */
    fun advance(count: Int, levels: List<Float>, bars: Int, seconds: Float): Boolean {
        if (count < position || count - position > TOO_FAR) {
            jump(count, levels, bars)
            position = maxOf(0.0, count - BEHIND)
            return true
        }
        val behind = count - position
        // Close to the even pace, a little faster or slower to keep the distance; at the end (a pause) it runs out softly.
        val speed = PER_SECOND * minOf(1 + 0.15 * (behind - BEHIND), 2 * behind)
        position = minOf(count.toDouble(), position + maxOf(0.0, speed) * seconds)
        val target = loudest(levels, bars)
        scale += (target - scale) * (1 - exp(-seconds / SCALE_TIME))
        if (count - position > 0.01 || abs(target - scale) > 0.005f * target) return true
        position = count.toDouble()
        scale = target
        return false
    }

    /** Shows the newest state at once, without a movement. */
    fun jump(count: Int, levels: List<Float>, bars: Int) {
        position = count.toDouble()
        scale = loudest(levels, bars)
    }

    private fun loudest(levels: List<Float>, bars: Int): Float {
        var max = QUIET_SCALE
        for (i in maxOf(0, levels.size - bars) until levels.size) if (levels[i] > max) max = levels[i]
        return minOf(1f, max)
    }

    /** The height of a level, 0 to 1. The square root lifts the quiet parts, as in the player. */
    fun height(level: Float): Float = sqrt(maxOf(0f, level) / scale).coerceIn(LOWEST, 1f)

    companion object {
        /** Levels that come per second. */
        const val PER_SECOND = 10.0

        /** The picture stays this many bars behind the newest level: a level that comes late does not stop the movement. */
        const val BEHIND = 1.5

        /** Further behind than this (the screen was off) it does not catch up, but goes on from there. */
        const val TOO_FAR = 6.0

        /** A bar is never measured against less than this, so that the hiss of a quiet room stays small. */
        const val QUIET_SCALE = 0.1f

        /** The lowest bar, also where nothing was recorded yet. */
        const val LOWEST = 0.06f

        /** The scale covers most of a change in this time (seconds). */
        const val SCALE_TIME = 0.25f

        /** The bars grow and shrink over this many places at both ends instead of being cut off. */
        const val END_PLACES = 3f

        /** What is left of a bar's size this many places from an end of the waveform. */
        fun atEnd(places: Float): Float {
            val t = (places / END_PLACES).coerceIn(0f, 1f)
            return t * t * (3 - 2 * t)
        }
    }
}
