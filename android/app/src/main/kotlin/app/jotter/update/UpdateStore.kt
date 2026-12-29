package app.jotter.update

import android.content.Context
import app.jotter.core.AppUpdate
import app.jotter.core.ReleaseChannel

/** What the updater remembers between runs. The options are in the app's settings. */
internal class UpdateStore(context: Context, name: String = "jotter_updates") {
    private val prefs = context.getSharedPreferences(name, Context.MODE_PRIVATE)

    /** The last check that got an answer, epoch millis. */
    var lastCheck by LongPref("lastCheck")
    /** When the found version was first seen. */
    var foundAt by LongPref("foundAt")
    /** When the found version was last offered; 0 = not yet. */
    var offeredAt by LongPref("offeredAt")
    /** "Update now" was tapped but Android did not allow installing yet: the settings page for that was opened then. */
    var wantedAt by LongPref("wantedAt")
    /** "Don't show again" for this version. */
    var dismissed by TextPref("dismissed")
    /** Android wants this version to be confirmed, or could not install it: it is offered instead of installed quietly. */
    var needsTap by TextPref("needsTap")
    /** The version there was a notification about. */
    var notified by TextPref("notified")
    /** Being installed because the user asked for it: they get told when it is done, since the app closes for it. */
    var installing by TextPref("installing")

    // Only for the watch app ([WatchUpdater]).
    /** The watch that answered last, and what it said ([app.jotter.core.WearUpdate.parse]). */
    var node by TextPref("node")
    var watch by TextPref("watch")
    /** How often the found version was sent without success. */
    var tries by LongPref("tries")

    /** The newer version found by the last check. */
    var found: AppUpdate?
        get() {
            val version = prefs.getString("version", null) ?: return null
            fun text(name: String) = prefs.getString(name, null).orEmpty()
            return AppUpdate(version, text("tag"), ReleaseChannel.fromId(text("channel")), text("page"), text("file"), text("url"), prefs.getLong("size", 0), text("digest"))
        }
        set(u) = prefs.edit()
            .putString("version", u?.version).putString("tag", u?.tag).putString("channel", u?.channel?.id).putString("page", u?.pageUrl)
            .putString("file", u?.fileName).putString("url", u?.url).putLong("size", u?.size ?: 0).putString("digest", u?.digest)
            .apply()

    private inner class LongPref(private val name: String) {
        operator fun getValue(owner: Any?, property: Any?) = prefs.getLong(name, 0)
        operator fun setValue(owner: Any?, property: Any?, value: Long) = prefs.edit().putLong(name, value).apply()
    }

    private inner class TextPref(private val name: String) {
        operator fun getValue(owner: Any?, property: Any?): String = prefs.getString(name, null).orEmpty()
        // Written before the process may end for the installation.
        operator fun setValue(owner: Any?, property: Any?, value: String) { prefs.edit().putString(name, value).commit() }
    }
}
