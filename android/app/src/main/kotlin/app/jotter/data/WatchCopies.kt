package app.jotter.data

import android.content.Context
import org.json.JSONObject

/**
 * The recordings that came from the watch, so that an edited version can be sent back to it (docs/wear-protocol.md). Matched by
 * the watch's id to the file name here, which follows renames. [sha] is the content the watch holds, [textSha] that of the title and transcript it has; [pending] means the file
 * still waits in the inbox and [name] is not one of the audio folder yet.
 */
data class WatchCopy(val id: String, val node: String, val name: String, val sha: String, val stamp: String, val at: Long, val pending: Boolean, val textSha: String = "")

class WatchCopies(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_watch_copies", Context.MODE_PRIVATE)

    fun all(): List<WatchCopy> = prefs.all.keys.mapNotNull { get(it) }

    fun get(id: String): WatchCopy? = prefs.getString(id, null)?.let { text ->
        runCatching {
            val o = JSONObject(text)
            WatchCopy(id, o.getString("node"), o.getString("name"), o.getString("sha"), o.optString("stamp"), o.getLong("at"), o.optBoolean("pending"), o.optString("text"))
        }.getOrNull()
    }

    fun add(id: String, node: String, name: String, sha: String, pending: Boolean) = synchronized(LOCK) {
        put(WatchCopy(id, node, name, sha, "", System.currentTimeMillis(), pending))
        // The watch may keep recordings for good, so there is no time limit, only a limit on the number.
        all().sortedByDescending { it.at }.drop(MAX).forEach { forget(it.id) }
    }

    fun renamed(from: String, to: String) = change({ !it.pending && it.name == from }) { it.copy(name = to, stamp = "") }

    /** A file left the inbox for the audio folder. */
    fun flushed(from: String, to: String) = change({ it.pending && it.name == from }) { it.copy(name = to, pending = false) }

    /** The file is deleted here: the watch keeps what it has, and another file of this name is not taken for it. */
    fun removed(name: String) = synchronized(LOCK) { all().filter { !it.pending && it.name == name }.forEach { forget(it.id) } }

    /** The file as it is now ([stamp]: size and time) is what the watch holds. */
    fun upToDate(id: String, stamp: String) = change({ it.id == id }) { it.copy(stamp = stamp) }

    fun delivered(id: String, sha: String) = change({ it.id == id }) { it.copy(sha = sha, stamp = "") }

    fun textDelivered(id: String, sha: String) = change({ it.id == id }) { it.copy(textSha = sha) }

    fun forget(id: String) = prefs.edit().remove(id).apply()

    private fun change(which: (WatchCopy) -> Boolean, to: (WatchCopy) -> WatchCopy) = synchronized(LOCK) {
        all().filter(which).forEach { put(to(it)) }
    }

    private fun put(c: WatchCopy) {
        val o = JSONObject().put("node", c.node).put("name", c.name).put("sha", c.sha).put("stamp", c.stamp).put("at", c.at).put("pending", c.pending).put("text", c.textSha)
        prefs.edit().putString(c.id, o.toString()).apply()
    }

    private companion object {
        val LOCK = Any()
        const val MAX = 200
    }
}
