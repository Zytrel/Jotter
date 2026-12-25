package app.jotter.core

import kotlin.math.abs
import kotlin.math.min

/**
 * The soft shading of the waveform: its bars are fully visible in the middle and fade towards transparent above and below
 * (the same numbers as in the Windows app). The fade is measured over the height of the whole waveform, not over each bar,
 * so short bars of quiet parts sit in the middle and keep their full color.
 */
object WaveFade {
    /** What is left of a bar at the very top and bottom. */
    const val EDGE = 0.12f
    /** The part around the middle (of half the height) that stays fully visible. */
    const val HOLD = 0.15f
    /** Points of a gradient that follows the curve closely enough for the eye. */
    const val STOP_COUNT = 17

    /** How visible (0 … 1) a bar is at [position], 0 at the top of the waveform and 1 at its bottom. */
    fun opacity(position: Float): Float {
        val distance = min(1f, abs(position - 0.5f) * 2)
        if (distance <= HOLD) return 1f
        val t = (distance - HOLD) / (1 - HOLD)
        return 1 - (1 - EDGE) * t * t * (3 - 2 * t)
    }

    /** The curve as gradient stops (position to opacity) from top to bottom, built once and shared. */
    val stops: List<Pair<Float, Float>> = List(STOP_COUNT) { i -> (i / (STOP_COUNT - 1f)).let { it to opacity(it) } }
}
