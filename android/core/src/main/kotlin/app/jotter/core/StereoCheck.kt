package app.jotter.core

/** What a two-channel recording really holds: two channels, or one that should be saved as mono. */
enum class StereoSound { Stereo, Left, Right }

/**
 * Many microphones report two channels but fill only one, or both with the same sound. Such a recording must not be heard on
 * one ear only. Same rule as the Windows app (StereoCheck.cs).
 */
class StereoCheck {
    private var left = 0.0
    private var right = 0.0
    private var difference = 0.0
    private var sum = 0.0

    /** The first [count] samples of both channels, interleaved, in whole frames. */
    fun add(samples: ShortArray, count: Int = samples.size) {
        var i = 0
        while (i + 1 < count) {
            val l = samples[i].toDouble()
            val r = samples[i + 1].toDouble()
            left += l * l; right += r * r; difference += (l - r) * (l - r); sum += (l + r) * (l + r)
            i += 2
        }
    }

    /** Exact silence: a blocked microphone, which says nothing about its channels. */
    val silent get() = left + right == 0.0

    val result: StereoSound
        get() {
            val all = left + right
            if (right <= left * DEAD) return StereoSound.Left   // silence on both as well
            if (left <= right * DEAD) return StereoSound.Right
            // The same sound twice; or with one side upside down, which would cancel out wherever the two are mixed.
            return if (difference <= all * SAME || sum <= all * SAME) StereoSound.Left else StereoSound.Stereo
        }

    /** One channel is missing or upside down: left as it is, it would be heard on one ear or cancel out. The same sound twice harms nothing. */
    val harmful get() = result != StereoSound.Stereo && !silent && difference > (left + right) * SAME

    private companion object {
        /** A channel this much weaker (power, 30 dB) than the other over the whole recording is a dead one with some noise. */
        const val DEAD = 1e-3
        /** Two channels whose difference is this weak (power, 40 dB) are the same sound twice. */
        const val SAME = 1e-4
    }
}
