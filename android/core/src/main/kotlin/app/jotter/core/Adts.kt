package app.jotter.core

/** One AAC frame out of an ADTS stream, without its header. */
class AdtsFrame(val profile: Int, val rateIndex: Int, val channels: Int, val data: ByteArray) {
    val rate get() = Adts.RATES[rateIndex]

    /** The two bytes (AudioSpecificConfig) that decoders and MPEG-4 files want instead of the header. */
    val config get() = byteArrayOf(((profile shl 3) or (rateIndex shr 1)).toByte(), (((rateIndex and 1) shl 7) or (channels shl 3)).toByte())
}

/**
 * AAC as an ADTS stream: each frame has a header of its own. So a recording can be read while it is still being written, and
 * one that was cut off is complete up to its last frame.
 */
object Adts {
    val RATES = listOf(96_000, 88_200, 64_000, 48_000, 44_100, 32_000, 24_000, 22_050, 16_000, 12_000, 11_025, 8_000, 7_350)
    /** Samples per frame and channel. */
    const val FRAME = 1024
}

/** Takes an ADTS stream apart, fed in blocks of any size. What is no frame is skipped. */
class AdtsReader {
    private var held = ByteArray(0)
    private var first: AdtsFrame? = null

    fun feed(block: ByteArray, size: Int = block.size, take: (AdtsFrame) -> Unit) {
        val all = held.copyOf(held.size + size)
        block.copyInto(all, held.size, 0, size)
        var at = 0
        while (at + HEADER <= all.size) {
            val length = lengthAt(all, at)
            if (length == 0) { at++; continue }
            if (at + length > all.size) break
            val header = if (all[at + 1].toInt() and 1 == 0) HEADER + 2 else HEADER   // two more bytes with a checksum
            val b2 = all[at + 2].toInt() and 255
            val frame = AdtsFrame((b2 shr 6) + 1, (b2 shr 2) and 15, ((b2 and 1) shl 2) or ((all[at + 3].toInt() and 255) shr 6), all.copyOfRange(at + header, at + length))
            if (first == null) first = frame
            take(frame)
            at += length
        }
        held = all.copyOfRange(at, all.size)
    }

    /** The length of the frame whose header is at [at], 0 when there is none. All frames of a stream are of one kind. */
    private fun lengthAt(b: ByteArray, at: Int): Int {
        fun u(i: Int) = b[at + i].toInt() and 255
        if (u(0) != 0xFF || u(1) and 0xF6 != 0xF0) return 0
        val rateIndex = (u(2) shr 2) and 15
        val channels = ((u(2) and 1) shl 2) or (u(3) shr 6)
        if (rateIndex >= Adts.RATES.size || channels == 0) return 0
        first?.let { if (it.rateIndex != rateIndex || it.channels != channels) return 0 }
        val length = ((u(3) and 3) shl 11) or (u(4) shl 3) or (u(5) shr 5)
        return if (length > HEADER + 2) length else 0
    }

    private companion object { const val HEADER = 7 }
}
