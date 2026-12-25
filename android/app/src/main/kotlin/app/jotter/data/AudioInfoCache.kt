package app.jotter.data

import android.content.Context
import android.media.MediaMetadataRetriever
import android.net.Uri

data class AudioInfo(val durationMs: Long, val size: Long)

/** Duration and size per recording, remembered across starts; an entry is tied to the file's modification time. */
class AudioInfoCache(private val context: Context) {
    private val prefs = context.getSharedPreferences("jotter_audio_info", Context.MODE_PRIVATE)

    private fun key(note: Note) = key(note.audio.uri, note.modifiedAt)
    private fun key(uri: Uri, modifiedAt: Long) = "$uri|$modifiedAt"

    /**
     * The length of the recording at [uri] as it was at [modifiedAt], when the list has read it before. Null when it has not,
     * could not, or the folder gives no time for the file: then nothing says that this is still that recording.
     */
    fun durationOf(uri: Uri, modifiedAt: Long): Long? =
        if (modifiedAt <= 0L) null else prefs.getString(key(uri, modifiedAt), null)?.substringBefore('|')?.toLongOrNull()?.takeIf { it > 0L }

    fun cached(note: Note): AudioInfo? {
        val parts = prefs.getString(key(note), null)?.split('|') ?: return null
        return AudioInfo(parts[0].toLong(), parts[1].toLong())
    }

    /** Forgets the recordings that are gone or have changed (their entry is tied to the file's time); [notes] is the whole folder. */
    fun keepOnly(notes: List<Note>) {
        val current = notes.mapTo(HashSet()) { key(it) }
        val gone = prefs.all.keys.filter { it !in current }
        if (gone.isEmpty()) return
        val editor = prefs.edit()
        gone.forEach { editor.remove(it) }
        editor.apply()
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
