package app.jotter.share

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Build
import androidx.annotation.StringRes
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import app.jotter.R

/** What of a note goes to another app. The names are stored, see [LastShare]. */
enum class ShareKind(@param:StringRes val label: Int) { Text(R.string.share_text), Audio(R.string.share_audio), Both(R.string.share_both) }

/** The app a note was last shared with, what it got, and its name and icon as the phone shows them. */
class ShareTarget(val component: ComponentName, val kind: ShareKind, val label: String, val icon: ImageBitmap)

/** Remembers the app picked in Android's share sheet, for the quick row at the top of the share menu. */
object LastShare {
    private const val EXTRA_KIND = "app.jotter.share.KIND"
    private const val KEY_APP = "app"
    private const val KEY_KIND = "kind"

    private fun prefs(context: Context) = context.getSharedPreferences("jotter_share", Context.MODE_PRIVATE)

    /** Android's share sheet for [send]; it reports the picked app to [Receiver]. */
    fun chooser(context: Context, send: Intent, kind: ShareKind): Intent {
        // The share sheet adds the picked app to the intent, so it has to be mutable. One request code for each kind keeps their extras apart.
        val mutable = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
        val picked = PendingIntent.getBroadcast(
            context, kind.ordinal, Intent(context, Receiver::class.java).putExtra(EXTRA_KIND, kind.name),
            PendingIntent.FLAG_UPDATE_CURRENT or mutable,
        )
        return Intent.createChooser(send, null, picked.intentSender).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    }

    /** The last app, or null before the first share and when the app is gone or no longer takes shares from outside. */
    fun load(context: Context): ShareTarget? {
        val prefs = prefs(context)
        val component = prefs.getString(KEY_APP, null)?.let(ComponentName::unflattenFromString) ?: return null
        val kind = ShareKind.entries.firstOrNull { it.name == prefs.getString(KEY_KIND, null) } ?: return null
        val pm = context.packageManager
        val info = try { pm.getActivityInfo(component, 0) } catch (_: PackageManager.NameNotFoundException) { return null }
        if (!info.exported) return null
        val size = (24 * context.resources.displayMetrics.density).toInt()
        val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        info.loadIcon(pm).apply { setBounds(0, 0, size, size) }.draw(Canvas(bitmap))
        return ShareTarget(component, kind, info.loadLabel(pm).toString(), bitmap.asImageBitmap())
    }

    class Receiver : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            @Suppress("DEPRECATION")   // the typed variant needs Android 13
            val component = intent.getParcelableExtra<ComponentName>(Intent.EXTRA_CHOSEN_COMPONENT) ?: return
            val kind = intent.getStringExtra(EXTRA_KIND) ?: return
            prefs(context).edit().putString(KEY_APP, component.flattenToString()).putString(KEY_KIND, kind).apply()
        }
    }
}
