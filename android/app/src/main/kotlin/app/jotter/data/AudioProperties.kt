package app.jotter.data

import android.content.Context
import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.MediaMetadataRetriever

/** What a recording says about itself; null for what it does not tell. */
data class AudioProperties(
    val codec: String? = null,
    val bitsPerSecond: Long? = null,
    val sampleRate: Int? = null,
    val channels: Int? = null,
    val durationMs: Long? = null,
    val size: Long = 0,
) {
    companion object {
        /** Blocks: call on a background dispatcher. */
        fun read(context: Context, note: Note): AudioProperties {
            var result = AudioProperties(size = note.audio.length())
            val extractor = MediaExtractor()
            try {
                extractor.setDataSource(context, note.audio.uri, null)
                val format = (0 until extractor.trackCount).map { extractor.getTrackFormat(it) }
                    .firstOrNull { it.getString(MediaFormat.KEY_MIME)?.startsWith("audio/") == true }
                if (format != null) {
                    result = result.copy(
                        codec = codecName(format.getString(MediaFormat.KEY_MIME)),
                        bitsPerSecond = format.int(MediaFormat.KEY_BIT_RATE)?.toLong(),
                        sampleRate = format.int(MediaFormat.KEY_SAMPLE_RATE),
                        channels = format.int(MediaFormat.KEY_CHANNEL_COUNT),
                    )
                }
            } catch (e: Exception) {
                android.util.Log.w("Jotter", "Reading the audio format of ${note.fileName} failed: ${e.message}")
            } finally {
                extractor.release()
            }
            val retriever = MediaMetadataRetriever()
            try {
                retriever.setDataSource(context, note.audio.uri)
                result = result.copy(durationMs = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull()?.takeIf { it > 0 })
            } catch (e: RuntimeException) {
                android.util.Log.w("Jotter", "Reading the length of ${note.fileName} failed: ${e.message}")
            } finally {
                retriever.release()
            }
            return result
        }

        private fun MediaFormat.int(key: String): Int? = if (containsKey(key)) getInteger(key).takeIf { it > 0 } else null

        private fun codecName(mime: String?): String? = when (mime) {
            MediaFormat.MIMETYPE_AUDIO_AAC -> "AAC"
            MediaFormat.MIMETYPE_AUDIO_MPEG -> "MP3"
            MediaFormat.MIMETYPE_AUDIO_OPUS -> "Opus"
            MediaFormat.MIMETYPE_AUDIO_VORBIS -> "Vorbis"
            MediaFormat.MIMETYPE_AUDIO_FLAC -> "FLAC"
            MediaFormat.MIMETYPE_AUDIO_RAW -> "PCM"
            else -> null
        }
    }
}
