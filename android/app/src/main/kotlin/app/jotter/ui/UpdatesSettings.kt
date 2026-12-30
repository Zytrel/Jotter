package app.jotter.ui

import android.content.Context
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.jotter.BuildConfig
import app.jotter.MainViewModel
import app.jotter.R
import app.jotter.UiState
import app.jotter.core.ReleaseChannel
import app.jotter.core.WearUpdate
import app.jotter.update.AppUpdater
import app.jotter.update.InstallStep
import app.jotter.update.WatchStep
import app.jotter.update.WatchUpdater

/** The same options as on the "Updates" page of the Windows app. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun UpdatesSettings(state: UiState, vm: MainViewModel) {
    val s = state.settings
    val context = LocalContext.current
    val uri = LocalUriHandler.current
    val updater = vm.updater
    val u by updater.state.collectAsState()
    var allowed by remember { mutableStateOf(updater.mayInstall()) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { allowed = updater.mayInstall() }
    val on = s.checkForUpdates
    val small = MaterialTheme.typography.bodySmall
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    Page {
        SwitchRow(stringResource(R.string.check_for_updates), on) { v -> vm.updateSettings { it.copy(checkForUpdates = v) } }
        Choice(stringResource(R.string.update_channel), s.updateChannel.id, ReleaseChannel.entries.map { it.id to it.name }, enabled = on) { v ->
            vm.updateSettings { it.copy(updateChannel = ReleaseChannel.fromId(v)) }
        }
        Text(
            stringResource(
                when (s.updateChannel) {
                    ReleaseChannel.Release -> R.string.channel_release_note
                    ReleaseChannel.Beta -> R.string.channel_beta_note
                    ReleaseChannel.Alpha -> R.string.channel_alpha_note
                },
            ),
            style = small, color = muted,
        )
        // Android asks before every installation up to version 11.
        val auto = AppUpdater.QUIET_POSSIBLE && !BuildConfig.DEBUG
        SwitchRow(
            stringResource(R.string.auto_update), s.autoUpdate && auto,
            stringResource(if (AppUpdater.QUIET_POSSIBLE) R.string.auto_update_note else R.string.auto_update_old), enabled = on && auto,
        ) { v -> vm.updateSettings { it.copy(autoUpdate = v) } }
        if (on && auto && s.autoUpdate && !allowed) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.update_not_allowed), Modifier.weight(1f), style = small, color = MaterialTheme.colorScheme.error)
                TextButton(onClick = { allowInstalling(context, updater) }) { Text(stringResource(R.string.allow_dnd)) }
            }
        }
        SwitchRow(stringResource(R.string.update_popup), s.updatePopup, enabled = on) { v -> vm.updateSettings { it.copy(updatePopup = v) } }

        val found = u.found
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (found != null && found.installable && !BuildConfig.DEBUG) Button(onClick = { install(context, updater) }, enabled = u.step == null) { Text(stringResource(R.string.update_now)) }
            OutlinedButton(onClick = { updater.checkNow() }, enabled = !u.checking) { Text(stringResource(R.string.check_now)) }
            if (found != null) OutlinedButton(onClick = { runCatching { uri.openUri(found.pageUrl) } }) { Text(stringResource(R.string.update_open_page)) }
        }
        val error = u.checkError
        when {
            u.checking -> Text(stringResource(R.string.update_checking), color = SecondaryText)
            error != null -> Text(stringResource(R.string.update_check_failed, error), color = MaterialTheme.colorScheme.error)
            found != null -> Text(stringResource(R.string.update_available, found.version), color = SecondaryText)
            u.upToDate -> Text(stringResource(R.string.update_up_to_date), color = SecondaryText)
        }
        if (found != null && !u.checking && allowed && updater.quietly(found, s)) Text(stringResource(R.string.update_soon), style = small, color = muted)
        if (BuildConfig.DEBUG) Text(stringResource(R.string.update_debug), style = small, color = muted)
        WatchUpdates()
    }
}

/** Only there once a watch with a Jotter that takes updates from the phone has answered. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun WatchUpdates() {
    val context = LocalContext.current
    val updater = remember { WatchUpdater.get(context) }
    val w by updater.state.collectAsState()
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { updater.ask() }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { if (it != null) updater.sendFile(it) }
    val watch = w.watch ?: return
    val found = w.found
    val step = w.step
    val error = w.error
    val red = MaterialTheme.colorScheme.error
    SectionLabel(stringResource(R.string.watch_update_title))
    Text(stringResource(R.string.watch_update_version, watch.version), color = MaterialTheme.colorScheme.onSurfaceVariant)
    when {
        step is WatchStep.Downloading -> Text(stringResource(R.string.update_downloading, step.percent), color = SecondaryText)
        step is WatchStep.Sending -> Text(stringResource(R.string.watch_update_sending, step.percent), color = SecondaryText)
        step == WatchStep.Sent -> Text(stringResource(R.string.watch_update_sent), color = SecondaryText)
        error != null -> Text(stringResource(R.string.watch_update_failed, error), color = red)
        watch.stage == WearUpdate.Stage.Waiting -> Text(stringResource(R.string.watch_update_waiting, watch.next), color = SecondaryText)
        watch.stage == WearUpdate.Stage.Ask -> Text(stringResource(R.string.watch_update_ask, watch.next), color = SecondaryText)
        watch.stage == WearUpdate.Stage.Blocked -> Text(stringResource(R.string.watch_update_blocked), color = red)
        watch.stage == WearUpdate.Stage.Failed -> Text(stringResource(R.string.watch_update_failed, watch.why), color = red)
        found != null -> Text(stringResource(R.string.watch_update_available, found.version), color = SecondaryText)
    }
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        if (step is WatchStep.Downloading || step is WatchStep.Sending) OutlinedButton(onClick = { updater.cancel() }) { Text(stringResource(R.string.cancel)) }
        else {
            if (found != null && found.installable && !BuildConfig.DEBUG) Button(onClick = { updater.sendNow() }) { Text(stringResource(R.string.watch_update_now)) }
            OutlinedButton(onClick = { runCatching { picker.launch(arrayOf("application/vnd.android.package-archive", "application/octet-stream")) } }) { Text(stringResource(R.string.watch_update_file)) }
        }
    }
}

/** Jotter may only install anything after the user allowed it on a page of the system settings. */
private fun allowInstalling(context: Context, updater: AppUpdater) { runCatching { context.startActivity(updater.permissionIntent()) } }

private fun install(context: Context, updater: AppUpdater) {
    val allowed = updater.mayInstall()
    updater.installNow()
    if (!allowed) allowInstalling(context, updater)
}

/** The popup for a new version, then the progress of its installation, or why it failed. */
@Composable
fun UpdateDialogs(updater: AppUpdater) {
    val u by updater.state.collectAsState()
    val context = LocalContext.current
    val uri = LocalUriHandler.current
    val found = u.found
    val step = u.step
    val error = u.installError
    when {
        step != null -> AlertDialog(
            onDismissRequest = { },
            title = { Text(stringResource(R.string.update_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    when (step) {
                        is InstallStep.Downloading -> {
                            Text(stringResource(R.string.update_downloading, step.percent))
                            LinearProgressIndicator(progress = { step.percent / 100f }, Modifier.fillMaxWidth(), color = Secondary)
                        }
                        InstallStep.Waiting -> { Text(stringResource(R.string.update_waiting)); LinearProgressIndicator(Modifier.fillMaxWidth(), color = Secondary) }
                        InstallStep.Installing -> { Text(stringResource(R.string.update_installing)); LinearProgressIndicator(Modifier.fillMaxWidth(), color = Secondary) }
                    }
                }
            },
            confirmButton = { TextButton(onClick = { updater.cancelInstall() }) { Text(stringResource(R.string.cancel)) } },
        )
        error != null -> AlertDialog(
            onDismissRequest = { updater.closeError() },
            title = { Text(stringResource(R.string.update_title)) },
            text = { Text(stringResource(R.string.update_failed, error), color = MaterialTheme.colorScheme.error) },
            confirmButton = { TextButton(onClick = { updater.closeError() }) { Text(stringResource(R.string.close)) } },
            dismissButton = found?.let { { TextButton(onClick = { updater.closeError(); runCatching { uri.openUri(it.pageUrl) } }) { Text(stringResource(R.string.update_open_page)) } } },
        )
        u.offer && found != null -> {
            var dontShow by remember { mutableStateOf(false) }
            val installable = found.installable && !BuildConfig.DEBUG
            AlertDialog(
                onDismissRequest = { updater.closeOffer(dontShow) },
                title = { Text(stringResource(R.string.update_title)) },
                text = {
                    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Text(stringResource(R.string.update_text, found.version, BuildConfig.VERSION_NAME))
                        val note = when {
                            BuildConfig.DEBUG -> R.string.update_debug
                            !installable -> R.string.update_unverified
                            updater.mayInstall() -> R.string.update_closes
                            else -> R.string.update_allow_first
                        }
                        Text(stringResource(note), style = MaterialTheme.typography.bodySmall)
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(dontShow, role = Role.Checkbox) { dontShow = it },
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Checkbox(dontShow, onCheckedChange = null)
                            Text(stringResource(R.string.update_dont_show), color = MaterialTheme.colorScheme.onSurface)
                        }
                    }
                },
                confirmButton = {
                    if (installable) TextButton(onClick = { updater.closeOffer(false); install(context, updater) }) { Text(stringResource(R.string.update_now)) }
                    else TextButton(onClick = { updater.closeOffer(dontShow); runCatching { uri.openUri(found.pageUrl) } }) { Text(stringResource(R.string.update_open_page)) }
                },
                dismissButton = {
                    Row {
                        if (installable) TextButton(onClick = { updater.closeOffer(dontShow); runCatching { uri.openUri(found.pageUrl) } }) { Text(stringResource(R.string.update_page_short)) }
                        TextButton(onClick = { updater.closeOffer(dontShow) }) { Text(stringResource(R.string.update_later)) }
                    }
                },
            )
        }
    }
}
