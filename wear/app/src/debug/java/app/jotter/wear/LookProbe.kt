package app.jotter.wear

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.util.Base64
import android.util.Log
import com.google.android.gms.wearable.PutDataRequest
import com.google.android.gms.wearable.Wearable

/** Temporary: writes the data item as the phone would. */
class LookProbe : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val data = Base64.decode(intent.getStringExtra("look"), Base64.DEFAULT)
        Wearable.getDataClient(context.applicationContext).putDataItem(PutDataRequest.create("/jotter/look/v1").setData(data).setUrgent())
            .addOnCompleteListener { Log.i("LookProbe", "put ${it.isSuccessful} ${it.exception}") }
    }
}
