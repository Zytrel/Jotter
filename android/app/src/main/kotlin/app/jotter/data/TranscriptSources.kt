package app.jotter.data

import android.content.Context
import app.jotter.core.SourceStore
import app.jotter.core.TranscriptSource
import java.security.MessageDigest

/** Remembers on this phone what made each transcript, or with [titles] what wrote each title. */
class TranscriptSources(context: Context, titles: Boolean = false) : SourceStore {
    private val prefs = context.getSharedPreferences(if (titles) "jotter_title_sources" else "jotter_sources", Context.MODE_PRIVATE)

    override fun get(key: String): Pair<TranscriptSource?, Boolean> {
        val value = prefs.getString(key, null) ?: return null to false
        return TranscriptSource.decode(value.drop(1)) to value.startsWith("1")
    }

    override fun set(key: String, source: TranscriptSource, dirty: Boolean) {
        prefs.edit().putString(key, (if (dirty) "1" else "0") + source.encode()).apply()
    }

    /** The transcript was edited by hand: what made it stays with the new text, and that it was edited (Windows does not transcribe it again then). */
    fun move(oldKey: String, newKey: String) {
        val source = get(oldKey).first ?: return
        if (oldKey == newKey) return
        prefs.edit().remove(oldKey).apply()
        set(newKey, source.copy(edited = true), true)
    }

    companion object {
        fun key(name: String, content: ByteArray) =
            TranscriptSource.key(name, MessageDigest.getInstance("MD5").digest(content).joinToString("") { "%02x".format(it) })
    }
}
