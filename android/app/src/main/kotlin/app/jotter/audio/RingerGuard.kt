package app.jotter.audio

import android.app.NotificationManager
import android.content.Context
import android.content.Intent
import android.media.AudioManager
import android.provider.Settings
import android.util.Log

/**
 * Silences calls and notifications for the length of a recording and puts the device back the way it was.
 *
 * With Do Not Disturb access, Jotter switches Do Not Disturb to "alarms only": no ringing and no vibration, but an alarm still
 * goes off. Without that access Android only lets an app switch the ringer to vibrate, so that is the fallback.
 *
 * What was changed is written to disk before the change, so a recording that ends in a crash or a killed process is put right the
 * next time the app's process starts ([recover]). The device is only put back while it is still in the state Jotter set: a change
 * the user made in the meantime is kept.
 */
object RingerGuard {
    private const val PREFS = "jotter_ringer"
    private const val KEY_KIND = "kind"
    private const val KEY_BEFORE = "before"
    private const val KIND_DND = "dnd"
    private const val KIND_VIBRATE = "vibrate"
    private const val TAG = "JotterRinger"

    /** Whether Jotter may switch Do Not Disturb, and so mute without vibration. */
    fun hasDndAccess(context: Context): Boolean =
        context.getSystemService(NotificationManager::class.java).isNotificationPolicyAccessGranted

    /** The system screen where the user grants Do Not Disturb access. */
    fun dndAccessIntent(): Intent =
        Intent(Settings.ACTION_NOTIFICATION_POLICY_ACCESS_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

    /** Mutes the device for a recording. Does nothing when it is already silent. */
    fun mute(context: Context) {
        recover(context)
        val notifications = context.getSystemService(NotificationManager::class.java)
        val audio = context.getSystemService(AudioManager::class.java)
        try {
            if (notifications.isNotificationPolicyAccessGranted) {
                // Do Not Disturb that is already on, in any form, is the user's own choice: leave it.
                if (notifications.currentInterruptionFilter != NotificationManager.INTERRUPTION_FILTER_ALL) return
                remember(context, KIND_DND, NotificationManager.INTERRUPTION_FILTER_ALL)
                notifications.setInterruptionFilter(NotificationManager.INTERRUPTION_FILTER_ALARMS)
            } else {
                val before = audio.ringerMode
                if (before != AudioManager.RINGER_MODE_NORMAL) return
                remember(context, KIND_VIBRATE, before)
                audio.ringerMode = AudioManager.RINGER_MODE_VIBRATE
            }
        } catch (e: SecurityException) {
            // Access was taken away between the check and the change.
            Log.w(TAG, "Cannot silence the device: ${e.message}")
            forget(context)
        }
    }

    /** Puts the device back after a recording, or after one that ended in a crash. */
    fun recover(context: Context) {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val kind = prefs.getString(KEY_KIND, null) ?: return
        val before = prefs.getInt(KEY_BEFORE, -1)
        try {
            when (kind) {
                KIND_DND -> {
                    val notifications = context.getSystemService(NotificationManager::class.java)
                    if (notifications.currentInterruptionFilter == NotificationManager.INTERRUPTION_FILTER_ALARMS) {
                        notifications.setInterruptionFilter(before)
                    }
                }
                KIND_VIBRATE -> {
                    val audio = context.getSystemService(AudioManager::class.java)
                    if (audio.ringerMode == AudioManager.RINGER_MODE_VIBRATE) audio.ringerMode = before
                }
            }
        } catch (e: SecurityException) {
            // Do Not Disturb access was taken away during the recording: the user has to switch it off themselves.
            Log.w(TAG, "Cannot restore the device: ${e.message}")
        }
        forget(context)
    }

    // commit(), not apply(): the note must be on disk before the device changes, or a crash right after it loses the way back.
    private fun remember(context: Context, kind: String, before: Int) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(KEY_KIND, kind).putInt(KEY_BEFORE, before).commit()
    }

    private fun forget(context: Context) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().clear().commit()
    }
}
