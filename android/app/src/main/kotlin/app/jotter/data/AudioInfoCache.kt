package app.jotter.data

import android.content.Context
import android.media.MediaMetadataRetriever

data class AudioInfo(val durationMs: Long, val size: Long)

/** Duration and size per recording, remembered across starts; an entry is tied to the file's modification time. */
class AudioInfoCache(private val context: Context) {
    private val prefs = context.getSharedPreferences("jotter_audio_info", Context.MODE_PRIVATE)

    private fun key(note: Note) = "${note.audio.uri}|${note.modifiedAt}"

    fun cached(note: Note): AudioInfo? {
        val parts = prefs.getString(key(note), null)?.split('|') ?: return null
        return AudioInfo(parts[0].toLong(), parts[1].toLong())
    }

    /** Blocks: call on a background dispatcher. A file that cannot be read gets duration 0. */
    fun read(note: Note) {
        val retriever = MediaMetadataRetriever()
        val duration = try {
            retriever.setDataSource(context, note.audio.uri)
            retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
        } catch (e: RuntimeException) {
            0L
        } finally {
            retriever.release()
        }
        prefs.edit().putString(key(note), "$duration|${note.audio.length()}").apply()
    }
}
