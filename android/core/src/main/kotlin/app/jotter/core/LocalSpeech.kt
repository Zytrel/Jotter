package app.jotter.core

import kotlin.math.abs
import kotlin.math.sqrt

/** The sample rate the on-device speech model hears. */
const val SPEECH_RATE = 16_000

/** Interleaved sound of any rate to 16 kHz mono, fed block by block: each output sample averages what it covers. */
class SpeechResampler(private val rate: Int, private val channels: Int) {
    private val step = rate.toDouble() / SPEECH_RATE
    private var frames = 0L   // input frames taken so far
    private var written = 0L
    private var sum = 0L
    private var count = 0
    private var rest = IntArray(0)

    fun feed(block: ShortArray, size: Int = block.size): ShortArray {
        val all = IntArray(rest.size + size)
        rest.copyInto(all)
        for (i in 0 until size) all[rest.size + i] = block[i].toInt()
        val whole = all.size / channels
        rest = all.copyOfRange(whole * channels, all.size)
        var out = ShortArray((whole / step).toInt() + 2)
        var n = 0
        for (f in 0 until whole) {
            var mono = 0
            for (c in 0 until channels) mono += all[f * channels + c]
            sum += mono / channels
            count++
            frames++
            // Below 16 kHz one input frame covers several output samples.
            while (frames >= (written + 1) * step) {
                if (n == out.size) out = out.copyOf(n * 2 + 1)
                out[n++] = (sum / count).toShort()
                written++
                if (frames < (written + 1) * step) {
                    sum = 0
                    count = 0
                }
            }
        }
        return out.copyOf(n)
    }
}

/** A growing piece of sound. */
private class Samples(capacity: Int) {
    var data = ShortArray(capacity)
    var size = 0

    fun add(part: ShortArray) {
        if (size + part.size > data.size) data = data.copyOf(maxOf(data.size * 2, size + part.size))
        part.copyInto(data, size)
        size += part.size
    }

    fun take(count: Int): ShortArray {
        val head = data.copyOf(count)
        data.copyInto(data, 0, count, size)
        size -= count
        return head
    }
}

/** Cuts a long recording into pieces of at most 28 s, at the quietest tenth of a second after 18 s. */
class SpeechPieces(private val take: (ShortArray) -> Unit) {
    private val held = Samples(30 * SPEECH_RATE)

    fun feed(part: ShortArray) {
        held.add(part)
        while (held.size > MAX) take(held.take(quietest()))
    }

    fun finish() {
        if (held.size > 0) take(held.take(held.size))
    }

    private fun quietest(): Int {
        val window = SPEECH_RATE / 10
        return (MIN until MAX - window step window).minBy { at ->
            var loud = 0L
            for (i in at until at + window) loud += abs(held.data[i].toInt())
            loud
        } + window / 2
    }

    private companion object {
        const val MIN = 18 * SPEECH_RATE
        const val MAX = 28 * SPEECH_RATE
    }
}

/**
 * Cuts live speech at pauses, by loudness against the background noise: a phrase ends after 0.6 s of quiet or after 15 s.
 * Takes parts of a tenth of a second.
 */
class SpeechPhrases(private val say: (ShortArray) -> Unit) {
    private val before = ArrayDeque<ShortArray>()
    private val phrase = Samples(16 * SPEECH_RATE)
    private var parts = 0
    private var noise = 100.0
    private var quiet = 0

    fun feed(part: ShortArray) {
        val level = sqrt(part.sumOf { it.toDouble() * it } / maxOf(part.size, 1))
        noise = minOf(level, noise * 1.01).coerceAtLeast(30.0)
        val speech = level > maxOf(noise * 3, 150.0)
        if (parts == 0) {
            before.addLast(part)
            if (before.size > 4) before.removeFirst()
            if (speech) {
                before.forEach { phrase.add(it) }
                parts = before.size
                before.clear()
                quiet = 0
            }
            return
        }
        phrase.add(part)
        parts++
        quiet = if (speech) 0 else quiet + 1
        if (quiet >= 6 || parts >= 150) finish()
    }

    fun finish() {
        if (parts == 0) return
        parts = 0
        say(phrase.take(phrase.size))
    }
}

/** A stretch of the live preview: where both recognizers heard the same, [other] is null. Either reading may be empty. */
data class HeardPart(val text: String, val other: String? = null)

/** Android's live text checked word by word against the speech model's. */
object HeardCompare {
    /** Capitals and punctuation are not a difference in what was heard. */
    private fun key(word: String) = word.lowercase().filter { it.isLetterOrDigit() }

    private fun words(text: String) = text.split(Regex("\\s+")).filter { key(it).isNotEmpty() }

    fun compare(base: String, check: String): List<HeardPart> = compare(words(base), words(check))

    private fun compare(a: List<String>, b: List<String>): List<HeardPart> {
        val ka = a.map(::key)
        val kb = b.map(::key)
        // common[i][j]: words in common from a[i] and b[j] on.
        val common = Array(a.size + 1) { IntArray(b.size + 1) }
        for (i in a.indices.reversed()) for (j in b.indices.reversed()) {
            common[i][j] = if (ka[i] == kb[j]) common[i + 1][j + 1] + 1 else maxOf(common[i + 1][j], common[i][j + 1])
        }
        val result = mutableListOf<HeardPart>()
        val same = mutableListOf<String>()
        val mine = mutableListOf<String>()
        val theirs = mutableListOf<String>()
        fun endSame() {
            if (same.isNotEmpty()) result += HeardPart(same.joinToString(" "))
            same.clear()
        }
        fun endDifference() {
            if (mine.isNotEmpty() || theirs.isNotEmpty()) result += HeardPart(mine.joinToString(" "), theirs.joinToString(" "))
            mine.clear()
            theirs.clear()
        }
        var i = 0
        var j = 0
        while (i < a.size || j < b.size) {
            if (i < a.size && j < b.size && ka[i] == kb[j]) {
                endDifference()
                same += a[i]
                i++
                j++
            } else {
                endSame()
                if (j == b.size || (i < a.size && common[i + 1][j] >= common[i][j + 1])) mine += a[i++] else theirs += b[j++]
            }
        }
        endSame()
        endDifference()
        return result
    }

    /**
     * The end of the text while speaking, at most [window] words. One recognizer is ahead of the other: what follows the last
     * word both have is not a difference yet. Where the window begins inside a longer text, the two may not start at the same
     * word, so a difference there is left out too.
     */
    fun preview(base: String, check: String, window: Int = 120): List<HeardPart> {
        val a = words(base)
        val b = words(check)
        var parts = compare(a.takeLast(window), b.takeLast(window))
        if (a.size > window && parts.firstOrNull()?.other != null) parts = parts.drop(1)
        val last = parts.lastOrNull()
        if (last?.other != null) {
            parts = parts.dropLast(1)
            if (last.text.isNotEmpty()) parts = parts + HeardPart(last.text)
        }
        return parts
    }
}
