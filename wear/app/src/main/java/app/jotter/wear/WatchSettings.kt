package app.jotter.wear

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/** The two watch settings. Both default to on, which matches the previous behaviour. */
class WatchSettings private constructor(context: Context) {
    private val prefs = context.getSharedPreferences("settings", Context.MODE_PRIVATE)
    private val _autoSync = MutableStateFlow(prefs.getBoolean(KEY_AUTO_SYNC, true))
    private val _deleteAfterSync = MutableStateFlow(prefs.getBoolean(KEY_DELETE_AFTER_SYNC, true))

    /** Send finished notes to the phone on their own. When off, only "Send now" delivers them. */
    val autoSync: StateFlow<Boolean> = _autoSync

    /** Remove the audio from the watch once the phone has acknowledged it. */
    val deleteAfterSync: StateFlow<Boolean> = _deleteAfterSync

    fun setAutoSync(value: Boolean) {
        prefs.edit().putBoolean(KEY_AUTO_SYNC, value).apply()
        _autoSync.value = value
    }

    fun setDeleteAfterSync(value: Boolean) {
        prefs.edit().putBoolean(KEY_DELETE_AFTER_SYNC, value).apply()
        _deleteAfterSync.value = value
    }

    companion object {
        private const val KEY_AUTO_SYNC = "auto_sync"
        private const val KEY_DELETE_AFTER_SYNC = "delete_after_sync"

        @Volatile
        private var instance: WatchSettings? = null

        fun get(context: Context): WatchSettings =
            instance ?: synchronized(this) {
                instance ?: WatchSettings(context.applicationContext).also { instance = it }
            }
    }
}
