package app.jotter.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.IntentSenderRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.foundation.layout.Column
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.jotter.MainViewModel
import app.jotter.R

/** Settings block "Cloud upload: Google Drive": account, status, sign in/out. Kept separate from the rest of the settings screen. */
@Composable
fun DriveSection(vm: MainViewModel) {
    val d by vm.drive.state.collectAsState()
    val consent = rememberLauncherForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { r -> vm.driveConsentResult(r.data) }

    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(stringResource(R.string.drive_title), style = MaterialTheme.typography.titleMedium)
        if (d.signedIn) {
            Text(stringResource(R.string.drive_account, d.email))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                if (d.syncing) {
                    CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp)
                    Text(stringResource(R.string.drive_syncing))
                } else if (d.lastSync > 0) {
                    Text(stringResource(R.string.drive_last_sync, formatDateTime(d.lastSync)), style = MaterialTheme.typography.bodySmall)
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (d.needsSignIn && !d.syncing) {
                    Button(onClick = { vm.driveSignIn { sender -> consent.launch(IntentSenderRequest.Builder(sender).build()) } }) { Text(stringResource(R.string.drive_sign_in_again)) }
                } else {
                    Button(onClick = { vm.driveSync() }, enabled = !d.syncing) { Text(stringResource(R.string.drive_sync_now)) }
                }
                OutlinedButton(onClick = { vm.driveSignOut() }) { Text(stringResource(R.string.drive_sign_out)) }
            }
        } else {
            Button(onClick = { vm.driveSignIn { sender -> consent.launch(IntentSenderRequest.Builder(sender).build()) } }) { Text(stringResource(R.string.drive_sign_in)) }
        }
        d.error?.let { Text(stringResource(R.string.drive_error, it), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
    }
}

private fun formatDateTime(millis: Long): String =
    java.text.DateFormat.getDateTimeInstance(java.text.DateFormat.MEDIUM, java.text.DateFormat.SHORT).format(java.util.Date(millis))
