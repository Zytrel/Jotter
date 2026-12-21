package app.jotter.core

import kotlin.math.PI
import kotlin.math.min
import kotlin.math.sin

/** The wave that runs through the bars of the waveform while a recording is being edited (the same numbers as in the Windows app). */
object WaveMotion {
    /** Time for one wave to pass a bar. */
    const val PERIOD_MS = 1400
    /** Fading the movement in and out. */
    const val FADE_MS = 300
    /** Bars from one crest to the next. */
    const val WAVELENGTH = 22f

    /**
     * The height (0 … 1) of bar [index] at [phase] (0 … 1, one period) when its resting height is [level]; [amount] (0 … 1) fades
     * the movement. In a trough a bar loses up to 30 %, on a crest it gains a tenth of the full height, so the flat placeholder
     * and silent parts move as well and loud bars stay inside.
     */
    fun level(level: Float, index: Int, phase: Float, amount: Float): Float {
        val crest = 0.5f + 0.5f * sin(2 * PI * (index / WAVELENGTH - phase)).toFloat()
        return min(1f, level * (1 - 0.3f * amount * (1 - crest)) + 0.1f * amount * crest)
    }
}
