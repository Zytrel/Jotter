package app.jotter.data

import android.content.Context
import app.jotter.core.Star
import app.jotter.core.StarStore

/** Remembers on this phone which notes are starred; shared through Google Drive. */
class Stars(context: Context) : StarStore {
    private val prefs = context.getSharedPreferences("jotter_stars", Context.MODE_PRIVATE)

    override fun get(name: String): Star? = Star.decode(prefs.getString(name.lowercase(), null))

    override fun put(name: String, star: Star) {
        prefs.edit().putString(name.lowercase(), star.encode()).apply()
    }

    override fun move(oldName: String, newName: String) {
        val value = prefs.getString(oldName.lowercase(), null) ?: return
        if (oldName.equals(newName, ignoreCase = true)) return
        prefs.edit().remove(oldName.lowercase()).putString(newName.lowercase(), value).apply()
    }
}
