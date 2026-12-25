package app.jotter.audio

import android.media.AudioFormat
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.MediaMuxer
import app.jotter.core.AudioEditFilter
import app.jotter.core.PcmReader
import app.jotter.core.PcmSource
import app.jotter.core.StereoCheck
import app.jotter.core.StereoSound
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder

/** Decoded audio in a private file: 16-bit little-endian samples, channels interleaved. */
class PcmFile(val file: File, override val sampleRate: Int, override val channels: Int, val bitRate: Int?) : PcmSource {
    /** One channel of this stereo sound. */
    fun only(side: StereoSound): PcmTrack {
        val both = this
        return PcmTrack(object : PcmSource {
            override val sampleRate = both.sampleRate
            override val channels = 1
            override fun open(): PcmReader = object : PcmReader {
                private val input = both.open()
                private var frames = ShortArray(0)

                override fun read(buffer: ShortArray): Int {
                    if (frames.size != buffer.size * 2) frames = ShortArray(buffer.size * 2)
                    val n = input.read(frames) / 2
                    for (i in 0 until n) buffer[i] = frames[i * 2 + if (side == StereoSound.Right) 1 else 0]
                    return n
                }

                override fun close() = input.close()
            }
        }, bitRate)
    }

    override fun open(): PcmReader = object : PcmReader {
        private val input = BufferedInputStream(FileInputStream(file), 1 shl 16)
        private var bytes = ByteArray(0)

        override fun read(buffer: ShortArray): Int {
            val wanted = (buffer.size - buffer.size % channels) * 2
            if (bytes.size < wanted) bytes = ByteArray(wanted)
            var got = 0
            while (got < wanted) {
                val n = input.read(bytes, got, wanted - got)
                if (n <= 0) break
                got += n
            }
            return toShorts(got, buffer)
        }

        private fun toShorts(count: Int, buffer: ShortArray): Int {
            val frameBytes = 2 * channels
            val usable = count - count % frameBytes
            ByteBuffer.wrap(bytes, 0, usable).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer().get(buffer, 0, usable / 2)
            return usable / 2
        }

        override fun close() = input.close()
    }
}

/** Sound to encode and the bitrate it had. */
class PcmTrack(val sound: PcmSource, val bitRate: Int?)

/** Decoding to PCM and encoding back to AAC in an .m4a, with the platform codecs. All calls block: use a background thread. */
object AudioCodec {
    private const val TIMEOUT_US = 10_000L
    private const val SAMPLES = 12
    private const val SAMPLE_US = 2_000_000L

    /** Decodes the first audio track of [source] into [target]. */
    fun decode(source: File, target: File, cancelled: () -> Boolean = { false }): PcmFile {
        val extractor = MediaExtractor()
        var codec: MediaCodec? = null
        try {
            extractor.setDataSource(source.path)
            val track = (0 until extractor.trackCount).firstOrNull {
                extractor.getTrackFormat(it).getString(MediaFormat.KEY_MIME)?.startsWith("audio/") == true
            } ?: error("The file has no audio track")
            extractor.selectTrack(track)
            val format = extractor.getTrackFormat(track)
            var rate = format.getInteger(MediaFormat.KEY_SAMPLE_RATE)
            var channels = format.getInteger(MediaFormat.KEY_CHANNEL_COUNT)
            val bitRate = if (format.containsKey(MediaFormat.KEY_BIT_RATE)) format.getInteger(MediaFormat.KEY_BIT_RATE) else null
            val decoder = MediaCodec.createDecoderByType(format.getString(MediaFormat.KEY_MIME)!!)
            codec = decoder
            decoder.configure(format, null, null, 0)
            decoder.start()
            val info = MediaCodec.BufferInfo()
            var chunk = ByteArray(0)
            BufferedOutputStream(FileOutputStream(target), 1 shl 16).use { out ->
                var inputDone = false
                while (true) {
                    if (cancelled()) throw kotlinx.coroutines.CancellationException("Decoding cancelled")
                    if (!inputDone) {
                        val i = decoder.dequeueInputBuffer(TIMEOUT_US)
                        if (i >= 0) {
                            val n = extractor.readSampleData(decoder.getInputBuffer(i)!!, 0)
                            if (n < 0) {
                                decoder.queueInputBuffer(i, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                                inputDone = true
                            } else {
                                decoder.queueInputBuffer(i, 0, n, extractor.sampleTime, 0)
                                extractor.advance()
                            }
                        }
                    }
                    val o = decoder.dequeueOutputBuffer(info, TIMEOUT_US)
                    if (o == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                        val f = decoder.outputFormat
                        rate = f.getInteger(MediaFormat.KEY_SAMPLE_RATE)
                        channels = f.getInteger(MediaFormat.KEY_CHANNEL_COUNT)
                        if (f.containsKey(MediaFormat.KEY_PCM_ENCODING) && f.getInteger(MediaFormat.KEY_PCM_ENCODING) != AudioFormat.ENCODING_PCM_16BIT)
                            error("The decoder does not give 16-bit samples")
                    } else if (o >= 0) {
                        if (info.size > 0) {
                            val buf = decoder.getOutputBuffer(o)!!
                            buf.position(info.offset)
                            buf.limit(info.offset + info.size)
                            if (chunk.size < info.size) chunk = ByteArray(info.size)
                            buf.get(chunk, 0, info.size)
                            out.write(chunk, 0, info.size)
                        }
                        decoder.releaseOutputBuffer(o, false)
                        if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) break
                    }
                }
            }
            return PcmFile(target, rate, channels, bitRate)
        } finally {
            codec?.let { runCatching { it.stop() }; it.release() }
            extractor.release()
        }
    }

    /** The length of the first audio track in microseconds; 0 when it does not say. */
    fun durationUs(source: File): Long {
        val extractor = MediaExtractor()
        try {
            extractor.setDataSource(source.path)
            val format = audioTrack(extractor)?.let { extractor.getTrackFormat(it) } ?: return 0
            return if (format.containsKey(MediaFormat.KEY_DURATION)) format.getLong(MediaFormat.KEY_DURATION) else 0
        } finally {
            extractor.release()
        }
    }

    private fun audioTrack(extractor: MediaExtractor) = (0 until extractor.trackCount).firstOrNull {
        extractor.getTrackFormat(it).getString(MediaFormat.KEY_MIME)?.startsWith("audio/") == true
    }

    /**
     * Listens into a stereo recording at up to [SAMPLES] moments spread over it (a long one is not decoded whole) and says what
     * its two channels hold; null when it is not a stereo recording.
     */
    fun sampleChannels(source: File): StereoCheck? {
        val extractor = MediaExtractor()
        var codec: MediaCodec? = null
        try {
            extractor.setDataSource(source.path)
            val track = audioTrack(extractor) ?: return null
            extractor.selectTrack(track)
            val format = extractor.getTrackFormat(track)
            val duration = if (format.containsKey(MediaFormat.KEY_DURATION)) format.getLong(MediaFormat.KEY_DURATION) else 0L
            val decoder = MediaCodec.createDecoderByType(format.getString(MediaFormat.KEY_MIME)!!)
            codec = decoder
            decoder.configure(format, null, null, 0)
            decoder.start()
            val check = StereoCheck()
            val info = MediaCodec.BufferInfo()
            var samples = ShortArray(0)
            val moments = (duration / SAMPLE_US).toInt().coerceIn(1, SAMPLES)
            for (m in 0 until moments) {
                if (m > 0) decoder.flush()
                extractor.seekTo(duration * m / moments, MediaExtractor.SEEK_TO_CLOSEST_SYNC)
                val until = extractor.sampleTime + SAMPLE_US
                var inputDone = false
                while (true) {
                    if (!inputDone) {
                        val i = decoder.dequeueInputBuffer(TIMEOUT_US)
                        if (i >= 0) {
                            val n = if (extractor.sampleTime in 0 until until) extractor.readSampleData(decoder.getInputBuffer(i)!!, 0) else -1
                            if (n < 0) {
                                decoder.queueInputBuffer(i, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                                inputDone = true
                            } else {
                                decoder.queueInputBuffer(i, 0, n, extractor.sampleTime, 0)
                                extractor.advance()
                            }
                        }
                    }
                    val o = decoder.dequeueOutputBuffer(info, TIMEOUT_US)
                    if (o == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                        if (decoder.outputFormat.getInteger(MediaFormat.KEY_CHANNEL_COUNT) != 2) return null
                    } else if (o >= 0) {
                        if (info.size > 0) {
                            val buf = decoder.getOutputBuffer(o)!!
                            buf.position(info.offset)
                            buf.limit(info.offset + info.size)
                            if (samples.size < info.size / 2) samples = ShortArray(info.size / 2)
                            buf.order(ByteOrder.LITTLE_ENDIAN).asShortBuffer().get(samples, 0, info.size / 2)
                            check.add(samples, info.size / 2)
                        }
                        decoder.releaseOutputBuffer(o, false)
                        if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) break
                    }
                }
            }
            return check
        } finally {
            codec?.let { runCatching { it.stop() }; it.release() }
            extractor.release()
        }
    }

    /** What [encodeM4a] encodes with: about the bitrate the recording had (the encoder rejects nothing in this range), otherwise 128 kbps. */
    fun bitRateFor(pcm: PcmFile): Int = bitRateFor(pcm.bitRate)

    private fun bitRateFor(had: Int?): Int = (had ?: 128_000).coerceIn(32_000, 320_000)

    /** Encodes [pcm] through [filter] as AAC-LC into an MPEG-4 file ([target], an .m4a). */
    fun encodeM4a(pcm: PcmFile, filter: AudioEditFilter, target: File) = encodeM4a(PcmTrack(pcm, pcm.bitRate), filter, target)

    /** Encodes [track] through [filter] as AAC-LC into an MPEG-4 file ([target], an .m4a). */
    fun encodeM4a(track: PcmTrack, filter: AudioEditFilter, target: File) {
        val pcm = track.sound
        val channels = pcm.channels
        val rate = pcm.sampleRate
        val bitRate = bitRateFor(track.bitRate)
        val format = MediaFormat.createAudioFormat(MediaFormat.MIMETYPE_AUDIO_AAC, rate, channels).apply {
            setInteger(MediaFormat.KEY_AAC_PROFILE, MediaCodecInfo.CodecProfileLevel.AACObjectLC)
            setInteger(MediaFormat.KEY_BIT_RATE, bitRate)
            setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, 16384)
        }
        val encoder = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_AUDIO_AAC)
        var muxer: MediaMuxer? = null
        var muxerStarted = false
        try {
            encoder.configure(format, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            encoder.start()
            val mux = MediaMuxer(target.path, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)
            muxer = mux
            var muxed = -1
            val info = MediaCodec.BufferInfo()
            val input = ShortArray(4096 * channels)
            val pending = ShortArray(input.size)
            var pendingLength = 0
            var pendingPos = 0
            var framesQueued = 0L
            var sourceDone = false
            var inputDone = false
            pcm.open().use { reader ->
                while (true) {
                    if (!inputDone) {
                        val i = encoder.dequeueInputBuffer(TIMEOUT_US)
                        if (i >= 0) {
                            while (pendingPos >= pendingLength && !sourceDone) {
                                val n = reader.read(input)
                                if (n <= 0) sourceDone = true
                                else { pendingLength = filter.filter(input, n, pending); pendingPos = 0 }
                            }
                            val time = framesQueued * 1_000_000L / rate
                            if (pendingPos >= pendingLength) {
                                encoder.queueInputBuffer(i, 0, 0, time, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                                inputDone = true
                            } else {
                                val buffer = encoder.getInputBuffer(i)!!
                                buffer.clear()
                                val room = buffer.capacity() / 2 / channels * channels
                                val count = minOf(room, pendingLength - pendingPos)
                                buffer.order(ByteOrder.LITTLE_ENDIAN).asShortBuffer().put(pending, pendingPos, count)
                                encoder.queueInputBuffer(i, 0, count * 2, time, 0)
                                pendingPos += count
                                framesQueued += count / channels
                            }
                        }
                    }
                    val o = encoder.dequeueOutputBuffer(info, TIMEOUT_US)
                    if (o == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                        muxed = mux.addTrack(encoder.outputFormat)
                        mux.start()
                        muxerStarted = true
                    } else if (o >= 0) {
                        if (info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG != 0) info.size = 0
                        if (info.size > 0 && muxerStarted) {
                            val buf = encoder.getOutputBuffer(o)!!
                            buf.position(info.offset)
                            buf.limit(info.offset + info.size)
                            mux.writeSampleData(muxed, buf, info)
                        }
                        encoder.releaseOutputBuffer(o, false)
                        if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) break
                    }
                }
            }
            if (!muxerStarted) error("The encoder produced no audio")
            // Not in finally: a failed stop leaves a broken file, which must not replace the recording.
            muxerStarted = false
            mux.stop()
        } finally {
            runCatching { encoder.stop() }
            encoder.release()
            muxer?.let { if (muxerStarted) runCatching { it.stop() }; it.release() }
        }
    }
}
