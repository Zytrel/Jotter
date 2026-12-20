package app.jotter.cloud

import android.content.Context
import app.jotter.core.SyncEntry
import org.json.JSONObject

/** What the Drive upload remembers (no secrets: Google's tokens stay in Play services). */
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

    fun entries(): MutableMap<String, SyncEntry> {
        val out = mutableMapOf<String, SyncEntry>()
        runCatching {
            val o = JSONObject(prefs.getString("entries", "{}") ?: "{}")
            o.keys().forEach { k -> o.getJSONObject(k).let { out[k] = SyncEntry(it.getString("id"), it.getLong("size"), it.getLong("modified")) } }
        }
        return out
    }

    fun saveEntries(map: Map<String, SyncEntry>) {
        val o = JSONObject()
        map.forEach { (k, v) -> o.put(k, JSONObject().put("id", v.driveId).put("size", v.size).put("modified", v.modified)) }
        prefs.edit().putString("entries", o.toString()).apply()
    }

    fun clear() { prefs.edit().clear().apply() }
}
