package app.jotter.cloud

import android.content.Context
import app.jotter.core.SyncEntry
import app.jotter.core.SyncFolders
import org.json.JSONObject

/** What the Drive sync remembers (no secrets: Google's tokens stay in Play services). */
class DriveStore(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_drive", Context.MODE_PRIVATE)

    var enabled: Boolean
        get() = prefs.getBoolean("enabled", false)
        set(v) { prefs.edit().putBoolean("enabled", v).apply() }
    var email: String
        get() = prefs.getString("email", "") ?: ""
        set(v) { prefs.edit().putString("email", v).apply() }
    var folderId: String
        get() = prefs.getString("folderId", "") ?: ""
        set(v) { prefs.edit().putString("folderId", v).apply() }
    var lastSync: Long
        get() = prefs.getLong("lastSync", 0)
        set(v) { prefs.edit().putLong("lastSync", v).apply() }

    /** Syncs in a row that failed although there was a network. */
    var failures: Int
        get() = prefs.getInt("failures", 0)
        set(v) { if (v != failures) prefs.edit().putInt("failures", v).apply() }

    private fun text(name: String) = prefs.getString(name, null)
    private fun store(changes: Map<String, String?>) {
        if (changes.isNotEmpty()) prefs.edit().apply { changes.forEach { (name, value) -> putString(name, value) } }.apply()   // null removes
    }

    /** Call before a sync of this audio folder: from here on [entries] are the ones of this folder. */
    fun useFolder(uri: String) = store(SyncFolders.use(uri, ::text))

    /** Another audio folder was chosen since the last sync that went through. */
    val folderChanged get() = SyncFolders.changed(::text)
    fun folderSettled() { if (folderChanged) store(SyncFolders.settled()) }

    /** The Drive folder is another one: what was known about other audio folders was about the old one. */
    fun forgetOtherFolders() = store(SyncFolders.aside(prefs.all.keys).associateWith { null })

    /** Drive file id to what the last sync of the current audio folder knew about it. */
    fun entries(): MutableMap<String, SyncEntry> {
        val out = linkedMapOf<String, SyncEntry>()
        runCatching {
            val o = JSONObject(text(SyncFolders.STATE) ?: "{}")
            o.keys().forEach { id ->
                o.getJSONObject(id).let { out[id] = SyncEntry(it.getString("name"), it.getString("md5"), it.getLong("rsize"), it.getLong("rmod"), it.getLong("lsize"), it.getLong("lmod"), it.optString("edits"), it.optString("origin"), it.optString("sha"), it.optString("note"), it.optString("ofetch"), it.optString("oup"), it.optString("rec")) }
            }
        }
        // The one-way version stored local name to (id, size, modified): keep those links, Drive's state is unknown until the next sync.
        if (out.isEmpty()) runCatching {
            val o = JSONObject(prefs.getString("entries", "{}") ?: "{}")
            o.keys().forEach { name -> o.getJSONObject(name).let { out[it.getString("id")] = SyncEntry(name, localSize = it.getLong("size"), localModified = it.getLong("modified")) } }
        }
        return out
    }

    fun saveEntries(map: Map<String, SyncEntry>) {
        val o = JSONObject()
        map.forEach { (id, v) ->
            o.put(id, JSONObject().put("name", v.name).put("md5", v.md5).put("rsize", v.remoteSize).put("rmod", v.remoteModified).put("lsize", v.localSize).put("lmod", v.localModified).put("edits", v.audioMark).put("origin", v.audioOrigin).put("sha", v.sha256).put("note", v.noteId).put("ofetch", v.originFetched).put("oup", v.uploadingOriginal).put("rec", v.recorded))
        }
        prefs.edit().putString(SyncFolders.STATE, o.toString()).remove("entries").apply()
    }

    /** The notes the last sync could not settle, with the reason (see DriveSync.problemOf). */
    var problems: Map<String, String>
        get() = runCatching {
            val o = JSONObject(prefs.getString("problems", null) ?: "{}")
            o.keys().asSequence().associateWith { o.getString(it) }
        }.getOrDefault(emptyMap())
        set(v) { prefs.edit().putString("problems", JSONObject(v).toString()).apply() }

    fun clear() { prefs.edit().clear().apply() }
}
