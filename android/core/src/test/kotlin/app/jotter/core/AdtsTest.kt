package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals

class AdtsTest {
    /** 44.1 kHz stereo AAC-LC, as Android's recorder writes it. */
    private fun frame(size: Int, fill: Int): ByteArray {
        val length = size + 7
        val header = intArrayOf(0xFF, 0xF1, (1 shl 6) or (4 shl 2), (2 shl 6) or (length shr 11), (length shr 3) and 255, ((length and 7) shl 5) or 31, 0xFC)
        return ByteArray(length) { if (it < 7) header[it].toByte() else fill.toByte() }
    }

    private fun read(stream: ByteArray, block: Int): List<AdtsFrame> {
        val frames = mutableListOf<AdtsFrame>()
        val reader = AdtsReader()
        stream.toList().chunked(block).forEach { reader.feed(it.toByteArray()) { f -> frames += f } }
        return frames
    }

    @Test fun framesComeOutTheSameHoweverTheStreamArrives() {
        val stream = frame(300, 1) + frame(5, 2) + frame(700, 0xFF)
        for (block in listOf(1, 13, 512, 5000)) {
            val frames = read(stream, block)
            assertEquals(listOf(300, 5, 700), frames.map { it.data.size })
            assertEquals(listOf(44_100 to 2), frames.map { it.rate to it.channels }.distinct())
            assertContentEquals(byteArrayOf(0x12, 0x10), frames.first().config)
        }
    }

    @Test fun aStreamCutOffKeepsItsWholeFrames() {
        val stream = frame(300, 1) + frame(300, 2)
        assertEquals(1, read(stream.copyOf(stream.size - 1), 100).size)
        assertEquals(0, read(ByteArray(0), 100).size)
    }

    @Test fun rubbishBetweenFramesIsSkipped() {
        val stream = frame(300, 1) + ByteArray(20) { 0xFF.toByte() } + frame(300, 2)
        assertEquals(listOf(1, 2), read(stream, 64).map { it.data[0].toInt() })
    }
}
