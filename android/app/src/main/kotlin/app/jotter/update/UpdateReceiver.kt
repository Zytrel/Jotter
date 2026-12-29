package app.jotter.update

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import androidx.core.app.NotificationCompat
import androidx.core.content.IntentCompat
import app.jotter.MainActivity
import app.jotter.R

/** Hears how an installation went, and in the new version that it was installed (declared in src/selfUpdate). */
class UpdateReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (!AppUpdater.AVAILABLE) return
        val updater = AppUpdater.get(context)
        when (intent.action) {
            Intent.ACTION_MY_PACKAGE_REPLACED -> updater.replaced()
            ACTION_STATUS -> {
                val tag = intent.getStringExtra(TAG).orEmpty()
                val asked = intent.getBooleanExtra(ASKED, false)
                when (val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
                    PackageInstaller.STATUS_PENDING_USER_ACTION -> updater.confirm(tag, asked, IntentCompat.getParcelableExtra(intent, Intent.EXTRA_INTENT, Intent::class.java))
                    PackageInstaller.STATUS_SUCCESS -> { }   // this process ends now; the new version hears of it above
                    else -> updater.ended(tag, asked, status, intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE))
                }
            }
        }
    }

    companion object {
        const val ACTION_STATUS = "app.jotter.update.STATUS"
        const val TAG = "tag"
        const val ASKED = "asked"
    }
}

/** The notifications about updates; a tap opens the app. */
internal object UpdateNotes {
    private const val CHANNEL = "updates"
    private const val ID = 7204
    private const val WATCH_ID = 7205

    fun available(context: Context, version: String) =
        show(context, context.getString(R.string.update_available, version), context.getString(R.string.update_tap_install))

    fun done(context: Context, version: String) =
        show(context, context.getString(R.string.update_done, version), context.getString(R.string.update_tap_open))

    /** About the watch app: [text] says what the user can do. */
    fun watch(context: Context, version: String, text: String) = show(context, context.getString(R.string.watch_update_available, version), text, WATCH_ID)

    fun clearWatch(context: Context) = context.getSystemService(NotificationManager::class.java).cancel(WATCH_ID)

    fun clear(context: Context) = context.getSystemService(NotificationManager::class.java).cancel(ID)

    private fun show(context: Context, title: String, text: String, id: Int = ID) {
        val manager = context.getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, context.getString(R.string.settings_updates), NotificationManager.IMPORTANCE_DEFAULT))
        val open = PendingIntent.getActivity(
            context, ID, Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        manager.notify(
            id,
            NotificationCompat.Builder(context, CHANNEL).setSmallIcon(R.drawable.ic_stat_feather)
                .setContentTitle(title).setContentText(text)
                .setStyle(NotificationCompat.BigTextStyle().bigText(text)).setContentIntent(open).setAutoCancel(true).build(),
        )
    }
}
