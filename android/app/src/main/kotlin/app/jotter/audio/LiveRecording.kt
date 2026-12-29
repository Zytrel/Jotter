package app.jotter.audio

import android.content.Context
import android.media.MediaCodec
import android.media.MediaFormat
import android.media.MediaMuxer
import app.jotter.core.Adts
import app.jotter.core.AdtsFrame
import app.jotter.core.AdtsReader
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * A recording that is read while it is being made. Some phones give the microphone to one listener only and silence to a
 * second one, so the live preview hears what the recorder writes: an ADTS stream (.aac) instead of an .m4a, which cannot be
 * read before its end. The recorder does not know about the reader and never waits for it. When the recording is over,
 * [toM4a] puts the same sound, untouched, into an .m4a.
 */
object LiveRecording {
    const val EXT = "aac"

    /** Reads all frames of [file]. */
    private fun frames(file: File, take: (AdtsFrame) -> Unit) {
        val reader = AdtsReader()
        val block = ByteArray(1 shl 16)
        file.inputStream().use { while (true) { val n = it.read(block); if (n <= 0) break; reader.feed(block, n, take) } }
    }

    /** The .m4a beside [recorded], for which [recorded] is removed; null when there is no sound in it. When it fails, [recorded] stays. */
    fun toM4a(context: Context, recorded: File): File? {
        val target = File(recorded.path.removeSuffix(".$EXT") + ".m4a")
        if (target.exists()) {   // complete: the app ended before the stream was removed
            recorded.delete()
            return target
        }
        var first: AdtsFrame? = null
        var count = 0L
        frames(recorded) { if (first == null) first = it; count++ }
        val kind = first ?: return null
        val made = File.createTempFile("recorded", ".m4a", context.cacheDir)
        try {
            val muxer = MediaMuxer(made.path, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)
            try {
                val format = formatOf(kind).apply { setInteger(MediaFormat.KEY_BIT_RATE, (recorded.length() * 8 * kind.rate / (count * Adts.FRAME)).toInt()) }
                val track = muxer.addTrack(format)
                muxer.start()
                val info = MediaCodec.BufferInfo()
                var n = 0L
                frames(recorded) {
                    info.set(0, it.data.size, n++ * Adts.FRAME * 1_000_000 / kind.rate, MediaCodec.BUFFER_FLAG_KEY_FRAME)
                    muxer.writeSampleData(track, ByteBuffer.wrap(it.data), info)
                }
                muxer.stop()
            } finally {
                muxer.release()
            }
            val length = count * Adts.FRAME * 1_000_000 / kind.rate
            check(AudioCodec.durationUs(made) > length - 500_000) { "The .m4a is too short" }
            check(made.renameTo(target)) { "Cannot put the .m4a in place" }   // both in the app's own storage: one step
            recorded.delete()
            return target
        } finally {
            made.delete()
        }
    }

    private fun formatOf(frame: AdtsFrame) = MediaFormat.createAudioFormat(MediaFormat.MIMETYPE_AUDIO_AAC, frame.rate, frame.channels)
        .apply { setByteBuffer("csd-0", ByteBuffer.wrap(frame.config)) }

    /** Decodes frames as they come. [take] gets interleaved samples, their number, the rate and the channels. */
    class Decoder(kind: AdtsFrame, private val take: (ShortArray, Int, Int) -> Unit) : AutoCloseable {
        private val codec = MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_AUDIO_AAC)
        private val info = MediaCodec.BufferInfo()
        private var rate = kind.rate
        private var channels = kind.channels
        private var time = 0L

        init {
            try {
                codec.configure(formatOf(kind), null, null, 0)
                codec.start()
            } catch (e: Exception) {
                codec.release()
                throw e
            }
        }

        fun feed(frame: AdtsFrame) {
            var tries = 0
            while (true) {
                val i = codec.dequeueInputBuffer(10_000)
                if (i >= 0) {
                    codec.getInputBuffer(i)!!.apply { clear(); put(frame.data) }
                    codec.queueInputBuffer(i, 0, frame.data.size, time, 0)
                    time += Adts.FRAME * 1_000_000L / frame.rate
                    break
                }
                check(++tries < 500) { "The decoder is stuck" }
                drain()
            }
            drain()
        }

        private fun drain() {
            while (true) {
                val o = codec.dequeueOutputBuffer(info, 0)
                if (o == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    rate = codec.outputFormat.getInteger(MediaFormat.KEY_SAMPLE_RATE)
                    channels = codec.outputFormat.getInteger(MediaFormat.KEY_CHANNEL_COUNT)
                } else if (o >= 0) {
                    val buffer = codec.getOutputBuffer(o)!!
                    buffer.position(info.offset)
                    buffer.limit(info.offset + info.size)
                    val samples = ShortArray(info.size / 2)
                    buffer.order(ByteOrder.LITTLE_ENDIAN).asShortBuffer().get(samples)
                    codec.releaseOutputBuffer(o, false)
                    if (samples.isNotEmpty()) take(samples, rate, channels)
                } else if (o == MediaCodec.INFO_TRY_AGAIN_LATER) return
            }
        }

        override fun close() {
            runCatching { codec.stop() }
            codec.release()
        }
    }
}
