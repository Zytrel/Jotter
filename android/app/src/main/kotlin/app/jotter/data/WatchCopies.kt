package app.jotter.data

import android.content.Context
import app.jotter.core.WatchCopy
import org.json.JSONObject

/**
 * The recordings that came from the watch, so that an edited version can be sent back to it (docs/wear-protocol.md). Matched by
 * the watch's id to the file name here, which follows renames. [pending] means the file still waits in the inbox and [name] is
 * not one of the audio folder yet.
 *
 * [sha] is the audio the watch holds and [textSha] the title and transcript it confirmed. What the phone has is remembered
 * beside them, so that a look at the recordings reads no file that did not change: [fileSha] is the audio as it was at [stamp]
 * (size and time), [textWant] the title and transcript as they were at [textStamp] (empty: nothing to send).
 */
class WatchCopies(private val context: Context) {
    private val mirrors = context.getSharedPreferences("jotter_watch_mirrors", Context.MODE_PRIVATE)

    /** The watches that have "Full sync" on. */
    fun mirroring(): Set<String> = mirrors.all.keys

    fun setMirroring(node: String, on: Boolean) {
        if (on) mirrors.edit().putBoolean(node, true).apply() else mirrors.edit().remove(node).apply()
    }

    private val prefs = context.getSharedPreferences("jotter_watch_copies", Context.MODE_PRIVATE)

    fun all(): List<WatchCopy> = prefs.all.keys.mapNotNull { get(it) }

    fun isEmpty() = prefs.all.isEmpty()

    fun get(id: String): WatchCopy? = prefs.getString(id, null)?.let { text ->
        runCatching {
            val o = JSONObject(text)
            WatchCopy(
                id, o.getString("node"), o.getString("name"), o.getString("sha"), o.optString("stamp"), o.getLong("at"), o.optBoolean("pending"),
                o.optString("text"), o.optString("file"), o.optString("textStamp"), o.optString("textWant"), o.optString("folder"), o.optString("miss"),
                o.optLong("deleted"), o.optString("started"), o.optLong("durationMs"),
            )
        }.getOrNull()
    }

    fun add(id: String, node: String, name: String, sha: String, folder: String?) = synchronized(LOCK) {
        put(WatchCopy(id, node, name, sha, "", System.currentTimeMillis(), pending = folder == null, folder = folder.orEmpty()))
        // The watch may keep recordings for good, so there is no time limit, only a limit on the number.
        all().sortedByDescending { it.at }.drop(MAX).forEach { forget(it.id) }
    }

    /**
     * "Full sync": a recording of the audio folder that the watch [node] does not have is listed there from now on, without
     * audio ([WatchCopy.holdsAudio]).
     */
    fun addListed(id: String, node: String, name: String, folder: String, started: String, durationMs: Long) = synchronized(LOCK) {
        put(WatchCopy(id, node, name, "", "", System.currentTimeMillis(), pending = false, folder = folder, started = started, durationMs = durationMs))
    }

    /** When the recording was made and how long it is, for a watch that lists it anew. */
    fun described(id: String, started: String, durationMs: Long) = update(id) { it.copy(started = started, durationMs = durationMs) }

    /** The watch [node] switched "Full sync" on (again): it gets every title and transcript anew, whatever it confirmed before. */
    fun resend(node: String) = change({ it.node == node && !it.isDeleted }) { it.copy(textSha = "", textStamp = "") }

    /** The watch [node] switched "Full sync" off: what it listed without audio is gone there. */
    fun unlist(node: String) = synchronized(LOCK) { all().filter { it.node == node && !it.holdsAudio && !it.isDeleted }.forEach { forget(it.id) } }

    fun renamed(folder: String, from: String, to: String) = change({ it.mayBeIn(folder) && it.name == from }) { it.renamedTo(folder, to) }

    /** A file left the inbox for the audio folder. */
    fun flushed(folder: String, from: String, to: String) = change({ it.pending && it.name == from }) { it.copy(name = to, pending = false, folder = folder) }

    /**
     * The recording was deleted in Jotter, here or on another device, by a person or because no speech was found in it: the copy
     * on the watch goes too. The entry stays until the watch
     * was told ([WatchReturn]), which may be later when the watch is out of reach. An older entry that was never matched to its
     * file is not proof enough and stays as it is.
     */
    fun deleted(folder: String, name: String) = change({ it.inFolder(folder) && it.name == name }) { it.copy(deleted = System.currentTimeMillis()) }

    /** The recording came back from "Recently deleted" before the watch was told: nothing is deleted there. */
    fun restored(folder: String, name: String, restoredName: String) = change({ it.wasDeletedAs(folder, name) }) {
        it.copy(name = restoredName, deleted = 0, stamp = "", textStamp = "")
    }

    /**
     * The deleted recording's file is here again and is what the watch has ([WatchCopy.isBack]): its entry goes on, and the
     * watch is told title, transcript, time and length anew. Forgetting the entry instead left a watch with "Full sync" with
     * two entries for the recording, the old one without a way to its audio.
     */
    fun revived(id: String) = update(id) {
        if (it.isDeleted) it.copy(deleted = 0, stamp = "", fileSha = "", textStamp = "", textSha = "", started = "", durationMs = 0) else it
    }

    /** Deletions that no watch answered for a long time (an older watch app does not) are given up. */
    fun expire(now: Long = System.currentTimeMillis()) = synchronized(LOCK) { all().filter { it.deletionExpired(now) }.forEach { forget(it.id) } }

    /** The file is gone here without anyone deleting the recording: the watch keeps what it has, and another file of this name is not taken for it. */
    fun removed(folder: String, name: String) = synchronized(LOCK) { all().filter { it.inFolder(folder) && it.name == name }.forEach { forget(it.id) } }

    /** Preserve any acknowledgement received while checking the audio of a legacy entry. */
    fun bind(copy: WatchCopy) = update(copy.id) {
        if (!it.pending && it.folder.isEmpty() && it.name == copy.name && it.node == copy.node)
            it.copy(folder = copy.folder, stamp = "", textStamp = "")
        else it
    }

    /** The recordings were moved to another folder under their names, except those in [left]: that name is another recording there. */
    fun folderMoved(from: String, to: String, left: Set<String>) = change({ it.folder == from && it.name !in left }) { it.copy(folder = to, stamp = "", textStamp = "") }

    /** The file [key] is not the one an entry without a folder came from. */
    fun missed(id: String, key: String) = update(id) { it.copy(miss = key) }

    /** The file as it is now ([stamp]: size and time) holds [fileSha]. */
    fun hashed(id: String, stamp: String, fileSha: String) = update(id) { it.copy(stamp = stamp, fileSha = fileSha) }

    /** The watch took the audio [sha]. */
    fun delivered(id: String, sha: String) = update(id) { it.copy(sha = sha) }

    /** The title and transcript as they are now ([textStamp]) make the payload [textWant]. */
    fun textSeen(id: String, textStamp: String, textWant: String) = update(id) { it.copy(textStamp = textStamp, textWant = textWant) }

    fun textDelivered(id: String, sha: String) = update(id) { it.copy(textSha = sha) }

    private fun update(id: String, to: (WatchCopy) -> WatchCopy) = synchronized(LOCK) {
        val old = get(id) ?: return@synchronized
        val next = to(old)
        if (next != old) put(next)
    }

    /** Under the lock like every change: one that is rewriting this recording's entry must not bring it back. */
    fun forget(id: String) = synchronized(LOCK) { prefs.edit().remove(id).apply() }

    private fun change(which: (WatchCopy) -> Boolean, to: (WatchCopy) -> WatchCopy) = synchronized(LOCK) {
        all().filter(which).forEach { put(to(it)) }
    }

    private fun put(c: WatchCopy) {
        val o = JSONObject().put("node", c.node).put("name", c.name).put("sha", c.sha).put("stamp", c.stamp).put("at", c.at).put("pending", c.pending)
            .put("text", c.textSha).put("file", c.fileSha).put("textStamp", c.textStamp).put("textWant", c.textWant).put("folder", c.folder).put("miss", c.miss).put("deleted", c.deleted)
            .put("started", c.started).put("durationMs", c.durationMs)
        prefs.edit().putString(c.id, o.toString()).apply()
    }

    companion object {
        private val LOCK = Any()
        /** Room for a watch that lists everything ("Full sync"); see [WatchCopy.unlisted]. */
        const val MAX = 2000
    }
}
