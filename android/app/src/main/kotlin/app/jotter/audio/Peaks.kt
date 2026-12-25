package app.jotter.audio

import android.content.Context
import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.net.Uri
import java.nio.ByteOrder
import kotlin.coroutines.coroutineContext
import kotlin.math.abs
import kotlin.math.sqrt
import kotlinx.coroutines.ensureActive

/** Loudness outline of a recording for the waveform in the player, like the desktop app draws it. */
object Peaks {
    /**
     * Decodes the audio and returns the loudest sample of each of [slices] equal time slices,
     * scaled to 0..1 by square root so quiet passages stay visible. Null if the file can't be decoded.
     */
    suspend fun of(context: Context, uri: Uri, slices: Int): FloatArray? {
        val extractor = MediaExtractor()
        var codec: MediaCodec? = null
        try {
            extractor.setDataSource(context, uri, null)
            val track = (0 until extractor.trackCount).firstOrNull {
                extractor.getTrackFormat(it).getString(MediaFormat.KEY_MIME)?.startsWith("audio/") == true
            } ?: return null
            val format = extractor.getTrackFormat(track)
            val durationUs = if (format.containsKey(MediaFormat.KEY_DURATION)) format.getLong(MediaFormat.KEY_DURATION) else 0L
            if (durationUs <= 0) return null
            extractor.selectTrack(track)
            val decoder = MediaCodec.createDecoderByType(format.getString(MediaFormat.KEY_MIME)!!)
            codec = decoder
            decoder.configure(format, null, null, 0)
            decoder.start()

            val peaks = FloatArray(slices)
            val info = MediaCodec.BufferInfo()
            var inputDone = false
            var outputDone = false
            var rate = if (format.containsKey(MediaFormat.KEY_SAMPLE_RATE)) format.getInteger(MediaFormat.KEY_SAMPLE_RATE) else 44_100
            var channels = if (format.containsKey(MediaFormat.KEY_CHANNEL_COUNT)) format.getInteger(MediaFormat.KEY_CHANNEL_COUNT).coerceAtLeast(1) else 1
            while (!outputDone) {
                coroutineContext.ensureActive()
                if (!inputDone) {
                    val index = decoder.dequeueInputBuffer(10_000)
                    if (index >= 0) {
                        val buffer = decoder.getInputBuffer(index)!!
                        val size = extractor.readSampleData(buffer, 0)
                        if (size < 0) {
                            decoder.queueInputBuffer(index, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                            inputDone = true
                        } else {
                            decoder.queueInputBuffer(index, 0, size, extractor.sampleTime, 0)
                            extractor.advance()
                        }
                    }
                }
                val index = decoder.dequeueOutputBuffer(info, 10_000)
                if (index == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    val out = decoder.outputFormat
                    rate = out.getInteger(MediaFormat.KEY_SAMPLE_RATE)
                    channels = out.getInteger(MediaFormat.KEY_CHANNEL_COUNT).coerceAtLeast(1)
                } else if (index >= 0) {
                    if (info.size > 0) {
                        val pcm = decoder.getOutputBuffer(index)!!.order(ByteOrder.nativeOrder()).asShortBuffer()
                        val first = info.offset / 2
                        val frames = info.size / 2 / channels
                        // Every fourth frame is plenty for a bar a few pixels wide.
                        var f = 0
                        while (f < frames) {
                            val us = info.presentationTimeUs + f * 1_000_000L / rate
                            val slice = (us * slices / durationUs).toInt().coerceIn(0, slices - 1)
                            var level = 0f   // the loudest channel
                            for (c in 0 until channels) level = maxOf(level, abs(pcm.get(first + f * channels + c).toInt()) / 32768f)
                            if (level > peaks[slice]) peaks[slice] = level
                            f += 4
                        }
                    }
                    decoder.releaseOutputBuffer(index, false)
                    if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) outputDone = true
                }
            }
            val max = peaks.max()
            if (max > 0) for (i in peaks.indices) peaks[i] = sqrt(peaks[i] / max)
            return peaks
        } catch (e: Exception) {
            if (e is kotlinx.coroutines.CancellationException) throw e
            return null
        } finally {
            runCatching { codec?.stop() }
            runCatching { codec?.release() }
            extractor.release()
        }
    }
}
