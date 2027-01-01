package app.jotter.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.background
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.SwitchDefaults
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import app.jotter.core.OldRecordings
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.animation.AnimatedVisibility
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.Build
import androidx.compose.material.icons.automirrored.filled.ListAlt
import androidx.compose.material.icons.filled.Cloud
import androidx.compose.material.icons.filled.Folder
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.GraphicEq
import androidx.compose.material.icons.filled.Palette
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.DropdownMenu
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Remove
import androidx.compose.material3.IconButton
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.ListItem
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.key
import androidx.compose.ui.semantics.heading
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.material3.Surface
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import android.os.Build
import androidx.annotation.RequiresApi
import app.jotter.speech.LanguagePack
import java.util.Locale
import kotlinx.coroutines.delay
import app.jotter.MainViewModel
import app.jotter.R
import androidx.compose.foundation.background
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material3.LinearProgressIndicator
import app.jotter.UiState
import app.jotter.audio.RingerGuard
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import app.jotter.KeyState
import app.jotter.update.AppUpdater
import app.jotter.core.CloudFailure
import app.jotter.core.CloudUse
import app.jotter.core.SpeechWay
import app.jotter.core.ApiProvider
import app.jotter.speech.LivePreview
import app.jotter.speech.LocalSpeech
import app.jotter.core.KeyField
import app.jotter.core.ModelCatalog
import app.jotter.core.OwedTitle
import app.jotter.core.BackupPrune
import app.jotter.core.NoteNaming
import app.jotter.data.MicPreset
import app.jotter.data.SAMPLE_RATES
import app.jotter.data.BIT_RATES
import app.jotter.data.SoundQuality
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

/** Where the settings screens lead to. */
enum class SettingsPage { Ui, Tuning, Processing, Files, Sync, Advanced, Cloud, Updates, About, ReleaseNotes }

/**
 * The settings categories, with what is set where it matters; in the modern look in two groups. With [selected] they stand
 * beside the page they open (wide tablets): the open one is marked and, in the classic look, the arrows are left out.
 */
@Composable
fun SettingsHome(state: UiState, vm: MainViewModel, onTrash: () -> Unit, modifier: Modifier = Modifier, selected: SettingsPage? = null, onOpen: (SettingsPage) -> Unit) {
    val s = state.settings
    val context = LocalContext.current
    val drive by vm.drive.state.collectAsState()
    val update by vm.updater.state.collectAsState()
    val beside = selected != null
    val transcription = stringResource(when {
        s.cloud.longOnly -> R.string.way_long
        s.cloud.way == SpeechWay.Phone -> R.string.way_phone
        s.cloud.way == SpeechWay.Cloud -> R.string.way_cloud
        else -> R.string.way_none
    })
    val storage = if (app.jotter.data.AppStorage.isAppStorage(context, s.folderUri)) stringResource(R.string.folder_app) else android.net.Uri.decode(s.folderUri).substringAfterLast(':')
    // The classic look explains the categories without a value, the cards leave them bare.
    @Composable
    fun category(page: SettingsPage, icon: androidx.compose.ui.graphics.vector.ImageVector, title: Int, value: String? = null, summary: Int? = null) =
        CategoryRow(icon, stringResource(title), value ?: summary?.takeUnless { ModernLook }?.let { stringResource(it) }, beside, selected == page) { onOpen(page) }
    val main = @Composable {
        category(SettingsPage.Ui, Icons.Filled.Palette, R.string.settings_ui, summary = R.string.settings_ui_summary)
        category(SettingsPage.Cloud, Icons.Filled.Cloud, R.string.settings_transcription, transcription)
        category(SettingsPage.Tuning, Icons.Filled.Tune, R.string.settings_tuning, summary = R.string.settings_tuning_summary)
        category(SettingsPage.Processing, Icons.Filled.GraphicEq, R.string.settings_processing, summary = R.string.settings_processing_summary)
        category(SettingsPage.Files, Icons.Filled.Folder, R.string.settings_storage, storage)
        category(SettingsPage.Sync, Icons.Filled.Sync, R.string.settings_sync, if (drive.signedIn) drive.email else stringResource(R.string.off))
        category(SettingsPage.Advanced, Icons.Filled.Build, R.string.settings_advanced, summary = R.string.settings_advanced_summary)
    }
    val other = @Composable {
        CategoryRow(Icons.Filled.Delete, stringResource(R.string.recently_deleted), null, beside, false, onTrash)
        if (AppUpdater.AVAILABLE) category(SettingsPage.Updates, Icons.Filled.SystemUpdate, R.string.settings_updates,
            update.found?.let { stringResource(R.string.update_available, it.version) }, R.string.settings_updates_summary)
        category(SettingsPage.About, Icons.Filled.Info, R.string.settings_about, summary = R.string.settings_about_summary)
        category(SettingsPage.ReleaseNotes, Icons.AutoMirrored.Filled.ListAlt, R.string.release_notes, summary = R.string.release_notes_summary)
    }
    if (ModernLook) Column(modifier.verticalScroll(rememberScrollState()).padding(horizontal = 16.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Group { main() }
        SectionLabel(stringResource(R.string.settings_other))
        Group { other() }
    } else Column(modifier.verticalScroll(rememberScrollState()).padding(horizontal = if (beside) 8.dp else 0.dp)) {
        main()
        other()
    }
}

@Composable
private fun CategoryRow(icon: androidx.compose.ui.graphics.vector.ImageVector, title: String, value: String?, beside: Boolean, selected: Boolean, onClick: () -> Unit) {
    val cards = ModernLook
    // The mark fades from one category to the next.
    val mark by animateColorAsState(if (selected) SelectedRow else if (cards) MaterialTheme.colorScheme.surfaceContainer else SelectedRow.copy(alpha = 0f), label = "category")
    ListItem(
        headlineContent = { Text(title) },
        supportingContent = value?.let { { Text(it, maxLines = if (cards) 1 else 2, overflow = TextOverflow.Ellipsis) } },
        leadingContent = { Icon(icon, null, tint = Secondary) },
        trailingContent = if (beside && !cards) null else { { Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null) } },
        colors = ListItemDefaults.colors(containerColor = Color.Transparent),
        modifier = Modifier.clip(RoundedCornerShape(if (beside && !cards) 12.dp else 0.dp)).background(mark).clickable(onClick = onClick),
    )
}

@Composable
fun SettingsTitle(page: SettingsPage) = stringResource(
    when (page) {
        SettingsPage.Ui -> R.string.settings_ui
        SettingsPage.Tuning -> R.string.settings_tuning
        SettingsPage.Processing -> R.string.settings_processing
        SettingsPage.Files -> R.string.settings_storage
        SettingsPage.Sync -> R.string.settings_sync
        SettingsPage.Advanced -> R.string.settings_advanced
        SettingsPage.Cloud -> R.string.settings_transcription
        SettingsPage.Updates -> R.string.settings_updates
        SettingsPage.About -> R.string.settings_about
        SettingsPage.ReleaseNotes -> R.string.release_notes
    },
)

@Composable
fun TuningSettings(state: UiState, vm: MainViewModel) {
    val s = state.settings
    Page {
        Choice(
            stringResource(R.string.mic_preset), s.micPreset.id,
            MicPreset.entries.map { it.id to presetName(it) },
        ) { v -> vm.updateSettings { it.copy(micPreset = MicPreset.fromId(v) ?: MicPreset.Voice) } }
        Note(presetHint(s.micPreset))
        Separator()
        // The level is a quick pick for the two values below it; changing one of them by hand shows "Custom".
        val quality = s.quality
        Choice(
            stringResource(R.string.sound_quality), quality?.id ?: CUSTOM,
            SoundQuality.entries.map { it.id to qualityName(it) } + if (quality == null) listOf(CUSTOM to stringResource(R.string.quality_custom)) else emptyList(),
        ) { v -> SoundQuality.fromId(v)?.let { q -> vm.updateSettings { it.copy(sampleRate = q.sampleRate, bitRate = q.bitRate) } } }
        Choice(
            stringResource(R.string.sample_rate), s.sampleRate.toString(),
            SAMPLE_RATES.map { it.toString() to "${(it / 1000.0).toString().removeSuffix(".0")} kHz" },
        ) { v -> vm.updateSettings { it.copy(sampleRate = v.toInt()) } }
        Choice(
            stringResource(R.string.bit_rate), s.bitRate.toString(),
            BIT_RATES.map { it.toString() to "${it / 1000} kbps" },
        ) { v -> vm.updateSettings { it.copy(bitRate = v.toInt()) } }
        Text(
            stringResource(R.string.quality_detail, s.bitRate / 8 * 3600 / 1_000_000),
            style = MaterialTheme.typography.bodySmall,
            color = SecondaryText,
        )
        Note(R.string.quality_hint)
    }
}

/** What happens to new recordings after they are saved (the same steps as in the Windows app). */
@Composable
fun ProcessingSettings(state: UiState, vm: MainViewModel) {
    val s = state.settings
    Page {
        Note(R.string.processing_intro)
        SwitchRow(stringResource(R.string.denoise_audio), s.denoiseAudio, stringResource(R.string.denoise_audio_note)) { v -> vm.updateSettings { it.copy(denoiseAudio = v) } }
        SwitchRow(stringResource(R.string.declick_audio), s.declickAudio, stringResource(R.string.declick_audio_note)) { v -> vm.updateSettings { it.copy(declickAudio = v) } }
        SwitchRow(stringResource(R.string.trim_silence), s.trimSilence, stringResource(R.string.trim_silence_note)) { v -> vm.updateSettings { it.copy(trimSilence = v) } }
        SwitchRow(stringResource(R.string.normalize_audio), s.normalizeAudio, stringResource(R.string.normalize_audio_note)) { v -> vm.updateSettings { it.copy(normalizeAudio = v) } }
        Separator()
        if (s.backupOriginals) Note(R.string.processing_backup_note)
        else Text(stringResource(R.string.processing_backup_off), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
    }
}

/** Shown as the sound quality when sample rate and bitrate match no level. */
private const val CUSTOM = "custom"

@Composable
private fun presetName(p: MicPreset) = stringResource(
    when (p) {
        MicPreset.Voice -> R.string.preset_voice
        MicPreset.Meeting -> R.string.preset_meeting
        MicPreset.Music -> R.string.preset_music
    },
)

private fun presetHint(p: MicPreset) = when (p) {
    MicPreset.Voice -> R.string.preset_voice_hint
    MicPreset.Meeting -> R.string.preset_meeting_hint
    MicPreset.Music -> R.string.preset_music_hint
}

@Composable
private fun qualityName(q: SoundQuality) = stringResource(
    when (q) {
        SoundQuality.High -> R.string.quality_high
        SoundQuality.Medium -> R.string.quality_medium
        SoundQuality.Low -> R.string.quality_low
    },
)

@Composable
fun FilesSettings(state: UiState, vm: MainViewModel, onTrash: () -> Unit) {
    val s = state.settings
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri -> if (uri != null) vm.chooseFolder(uri) }
    val drive by vm.drive.state.collectAsState()
    val sample = remember { NoteNaming.placeholderName(LocalDateTime.now(), emptyList()) + ".m4a" }
    Page {
        SectionLabel(stringResource(R.string.destination_folder), first = true)
        val context = LocalContext.current
        val appStorage = app.jotter.data.AppStorage.isAppStorage(context, s.folderUri)
        // The folder to move from, while the question is shown.
        var moveFrom by remember { mutableStateOf<String?>(null) }
        val source = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri -> if (uri != null) moveFrom = uri.toString() }
        Group {
            NavRow(
                if (appStorage) stringResource(R.string.folder_app) else android.net.Uri.decode(s.folderUri).substringAfterLast(':'),
                // With Google Drive on, the phone folder only serves as a cache for the upload.
                if (drive.signedIn) stringResource(R.string.cache_only) else if (appStorage) stringResource(R.string.folder_app_note) else null,
                onClick = null,
            )
            NavRow(
                stringResource(if (state.moving) R.string.moving else if (appStorage) R.string.move_from_folder else R.string.move_to_app),
                onClick = if (state.moving) null else { { if (appStorage) source.launch(null) else moveFrom = s.folderUri } },
            )
            if (!appStorage) NavRow(stringResource(R.string.folder_use_app), onClick = if (state.moving) null else { { vm.useAppStorage() } })
            NavRow(stringResource(R.string.choose_folder), onClick = if (state.moving) null else { { picker.launch(null) } })
            NavRow(stringResource(R.string.default_file_name), sample, onClick = null)
        }
        moveFrom?.let { from ->
            AlertDialog(
                onDismissRequest = { moveFrom = null },
                title = { Text(stringResource(R.string.move_title)) },
                text = { Text(stringResource(R.string.move_text, android.net.Uri.decode(from).substringAfterLast(':'))) },
                confirmButton = { TextButton(onClick = { moveFrom = null; vm.moveToAppStorage(from) }) { Text(stringResource(R.string.move_yes)) } },
                dismissButton = { TextButton(onClick = { moveFrom = null }) { Text(stringResource(R.string.cancel)) } },
            )
        }

        SectionLabel(stringResource(R.string.settings_deleting))
        SwitchRow(stringResource(R.string.confirm_delete), s.confirmDelete) { v -> vm.updateSettings { it.copy(confirmDelete = v) } }
        // Neither a question nor "Recently deleted": one tap and the note is gone from this phone.
        AnimatedVisibility(!s.confirmDelete && !s.trash) {
            Text(
                stringResource(if (drive.signedIn) R.string.confirm_delete_off_drive else R.string.confirm_delete_off),
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error,
            )
        }

        // "Delete old recordings": the period and what happens to them fade in under the switch.
        SwitchRow(stringResource(R.string.delete_old), s.deleteOld) { v -> vm.setDeleteOld(v, s.deleteOldValue, s.deleteOldUnit) }
        AnimatedVisibility(s.deleteOld) {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.delete_old_than), Modifier.weight(1f))
                    NumberPill(s.deleteOldValue, 1..OldRecordings.maxValue(s.deleteOldUnit), stringResource(R.string.delete_old_than), commitOnLeave = true) { n ->
                        vm.setDeleteOld(true, n, s.deleteOldUnit)
                    }
                    Choice(null, s.deleteOldUnit, OldRecordings.UNITS.map { it to unitName(it) }) { u -> vm.setDeleteOld(true, s.deleteOldValue, u) }
                }
                // What happens with the options as they are right now.
                Text(
                    stringResource(
                        when {
                            drive.signedIn && s.trash -> R.string.delete_old_note_drive_trash
                            drive.signedIn -> R.string.delete_old_note_drive_forever
                            s.trash -> R.string.delete_old_note_trash
                            else -> R.string.delete_old_note_forever
                        },
                    ),
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error,
                )
            }
        }
        state.oldAsk?.let { ask ->
            val period = pluralStringResource(
                when (ask.unit) {
                    OldRecordings.WEEKS -> R.plurals.period_weeks
                    OldRecordings.MONTHS -> R.plurals.period_months
                    OldRecordings.YEARS -> R.plurals.period_years
                    else -> R.plurals.period_days
                },
                ask.value, ask.value,
            )
            val what = stringResource(
                when {
                    drive.signedIn && s.trash -> R.string.delete_old_ask_drive_trash
                    drive.signedIn -> R.string.delete_old_ask_drive_forever
                    s.trash -> R.string.delete_old_ask_trash
                    else -> R.string.delete_old_ask_forever
                },
            )
            val kept = if (ask.starred > 0) "\n\n" + pluralStringResource(R.plurals.delete_old_starred, ask.starred, ask.starred) else ""
            AlertDialog(
                onDismissRequest = { vm.answerDeleteOld(false) },
                title = { Text(stringResource(R.string.delete_old)) },
                text = { Text(pluralStringResource(R.plurals.delete_old_ask, ask.count, ask.count, period) + " " + what + kept) },
                confirmButton = { TextButton(onClick = { vm.answerDeleteOld(true) }) { Text(pluralStringResource(R.plurals.delete_old_yes, ask.count, ask.count)) } },
                dismissButton = { TextButton(onClick = { vm.answerDeleteOld(false) }) { Text(stringResource(R.string.cancel)) } },
            )
        }

        SwitchRow(stringResource(R.string.recently_deleted_toggle), s.trash) { v -> vm.updateSettings { it.copy(trash = v) } }
        if (s.trash) {
            Choice(
                stringResource(R.string.keep_days), s.trashDays.toString(),
                listOf(7, 14, 30, 60, 90).map { it.toString() to stringResource(R.string.days_n, it) },
            ) { v -> vm.updateSettings { it.copy(trashDays = v.toInt()) } }
        }
        Group { NavRow(stringResource(R.string.open_recently_deleted), onClick = if (s.folderSet) onTrash else null) }

        SectionLabel(stringResource(R.string.settings_media_backups))
        SwitchRow(stringResource(R.string.hide_from_media), s.hideFromMedia) { v -> vm.updateSettings { it.copy(hideFromMedia = v) } }
        SwitchRow(stringResource(R.string.backup_originals), s.backupOriginals, stringResource(R.string.backup_originals_note)) { v -> vm.updateSettings { it.copy(backupOriginals = v) } }
        SwitchRow(stringResource(R.string.originals_in_drive), s.originalsInDrive, stringResource(R.string.originals_in_drive_note), enabled = s.backupOriginals) { v ->
            vm.updateSettings { it.copy(originalsInDrive = v) }
        }
        SwitchRow(stringResource(R.string.prune_backups), s.backupPrune) { v -> vm.updateSettings { it.copy(backupPrune = v) } }
        if (s.backupPrune) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                NumberPill(s.backupPruneValue, 1..9999, stringResource(R.string.prune_backups)) { n -> vm.updateSettings { it.copy(backupPruneValue = n) } }
                Choice(null, s.backupPruneUnit, BackupPrune.UNITS.map { it to unitName(it) }) { u ->
                    vm.updateSettings { it.copy(backupPruneUnit = u) }
                }
                Spacer(Modifier.weight(1f))
            }
        }
    }
}

@Composable
fun AdvancedSettings(state: UiState, vm: MainViewModel) {
    val s = state.settings
    Page {
        SwitchRow(stringResource(R.string.dim_screen), s.dimScreen, stringResource(R.string.dim_screen_note)) { v -> vm.updateSettings { it.copy(dimScreen = v) } }
        SwitchRow(stringResource(R.string.audio_loss_check), s.audioLossCheck, stringResource(R.string.audio_loss_note)) { v -> vm.updateSettings { it.copy(audioLossCheck = v) } }
        SwitchRow(stringResource(R.string.background_playback), s.backgroundPlayback, stringResource(R.string.background_playback_note)) { v -> vm.updateSettings { it.copy(backgroundPlayback = v) } }
        SilenceRow(s.silenceDevice) { v -> vm.updateSettings { it.copy(silenceDevice = v) } }
        SwitchRow(stringResource(R.string.pause_on_call), s.pauseOnCall, stringResource(R.string.pause_on_call_note)) { v -> vm.updateSettings { it.copy(pauseOnCall = v) } }
        SwitchRow(stringResource(R.string.pause_others_playing), s.pauseOthersPlaying, stringResource(R.string.pause_others_playing_note)) { v -> vm.updateSettings { it.copy(pauseOthersPlaying = v) } }
        SwitchRow(stringResource(R.string.pause_others_recording), s.pauseOthersRecording, stringResource(R.string.pause_others_recording_note)) { v -> vm.updateSettings { it.copy(pauseOthersRecording = v) } }
    }
}

/**
 * Muting without vibration needs Do Not Disturb access: turning the switch on asks for it, and while it is missing the row says
 * that the phone only vibrates. The access is checked again whenever the screen comes back from the system settings.
 */
@Composable
private fun SilenceRow(checked: Boolean, onChange: (Boolean) -> Unit) {
    val context = LocalContext.current
    var access by remember { mutableStateOf(RingerGuard.hasDndAccess(context)) }
    var asking by remember { mutableStateOf(false) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { access = RingerGuard.hasDndAccess(context) }
    val openAccess = { runCatching { context.startActivity(RingerGuard.dndAccessIntent()) } }

    SwitchRow(stringResource(R.string.silence_device), checked, stringResource(R.string.silence_note)) { v ->
        onChange(v)
        if (v && !access) asking = true
    }
    if (checked && !access) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                stringResource(R.string.silence_vibrate_only), Modifier.weight(1f),
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error,
            )
            TextButton(onClick = { openAccess() }) { Text(stringResource(R.string.allow_dnd)) }
        }
    }
    if (asking) {
        AlertDialog(
            onDismissRequest = { asking = false },
            title = { Text(stringResource(R.string.dnd_title)) },
            text = { Text(stringResource(R.string.dnd_text)) },
            confirmButton = { TextButton(onClick = { asking = false; openAccess() }) { Text(stringResource(R.string.allow_dnd)) } },
            dismissButton = { TextButton(onClick = { asking = false }) { Text(stringResource(R.string.vibrate_only)) } },
        )
    }
}

/** How recordings become text: on the phone, by a cloud service, or not at all; below it what that way needs. */
@Composable
fun CloudSettings(state: UiState, vm: MainViewModel) {
    val s = state.settings
    val use = s.cloud
    Page {
        Group {
            if (LocalSpeech.supported) RadioRow(stringResource(R.string.way_phone), stringResource(R.string.way_phone_note), use.way == SpeechWay.Phone) {
                vm.updateSettings { it.copy(onDevice = true) }
            }
            RadioRow(stringResource(R.string.way_cloud), stringResource(R.string.way_cloud_note), use.way == SpeechWay.Cloud) { vm.updateSettings { it.copy(onDevice = false, useCloud = true) } }
            RadioRow(stringResource(R.string.way_none), stringResource(R.string.way_none_note), use.way == SpeechWay.None) {
                vm.updateSettings { it.copy(onDevice = false, useCloud = false) }
            }
        }
        if (use.way == SpeechWay.None) return@Page
        if (use.phoneSpeech) {
            OnPhoneSettings(state, vm)
            if (use.longOnly && !state.speech.installed && state.speech.percent == null) Problem(stringResource(R.string.cloud_long_no_model))
        }
        SectionLabel(stringResource(R.string.cloud_section))
        if (use.phoneSpeech) SwitchRow(stringResource(R.string.cloud_long), s.cloudLong, stringResource(R.string.cloud_long_note)) { v -> vm.updateSettings { it.copy(cloudLong = v) } }
        if (use.cloudSpeech) {
            Choice(
                stringResource(R.string.cloud_transcription), s.provider.id,
                ApiProvider.entries.filter { it.transcribes }.map { it.id to it.displayName },
            ) { id -> vm.updateSettings { it.copy(provider = ApiProvider.fromId(id)) } }
            Choice(
                stringResource(R.string.speech_language), s.language,
                listOf("auto", "en", "de").map { it to languageName(it) },
            ) { code -> vm.updateSettings { it.copy(language = code) } }
            if (use.longOnly && state.speech.installed && s.provider != ApiProvider.CUSTOM && !state.hasKey) Problem(stringResource(R.string.cloud_long_no_key, s.provider.displayName))
        }
        SwitchRow(stringResource(R.string.cloud_titles_switch), s.cloudTitles, stringResource(if (use.phoneSpeech) R.string.cloud_titles_note_phone else R.string.cloud_titles_note)) { v -> vm.updateSettings { it.copy(cloudTitles = v) } }
        if (use.titles) {
            Choice(
                stringResource(R.string.cloud_titles), s.textProvider.id,
                ApiProvider.entries.filter { it.texts }.map { it.id to it.displayName },
            ) { id -> vm.updateSettings { it.copy(textProvider = ApiProvider.fromId(id)) } }
            if (s.textProvider != ApiProvider.CUSTOM && s.textProvider !in state.keys) Problem(stringResource(R.string.titles_key_missing, s.textProvider.displayName))
            // The provider refused to write a title: what it said about the newest recording without one.
            else state.notes.firstNotNullOfOrNull { n -> n.owedTitle?.takeIf { it.why == OwedTitle.Why.Refused || it.why == OwedTitle.Why.Settings } }?.let { Problem(owedTitleText(it, s.textProvider)) }
        }
        if (use.providers.isNotEmpty()) ProviderAccess(state, vm, use)
    }
}

/** Why a recording has only a plain title although [provider] should write it. */
@Composable
fun owedTitleText(owed: OwedTitle, provider: ApiProvider): String = when (owed.why) {
    OwedTitle.Why.Away -> stringResource(R.string.titles_owed_away, provider.displayName)
    OwedTitle.Why.NotSetUp -> stringResource(R.string.titles_owed_setup, provider.displayName)
    OwedTitle.Why.Refused ->
        if (CloudFailure.keyRefused(owed.message)) stringResource(R.string.titles_owed_key, provider.displayName)
        else stringResource(R.string.titles_owed_refused, provider.displayName, owed.message)
    OwedTitle.Why.Settings -> stringResource(R.string.titles_owed_settings, provider.displayName, owed.message)
}

/** What is missing for a chosen option, in red below it. */
@Composable
private fun Problem(text: String) = Text(text, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)

/** The speech model on the phone and the live preview. */
@Composable
private fun OnPhoneSettings(state: UiState, vm: MainViewModel) {
    val s = state.settings
    val speech = state.speech
    val context = LocalContext.current
    var confirmDelete by rememberSaveable { mutableStateOf(false) }
    val percent = speech.percent
    SectionLabel(stringResource(R.string.speech_model))
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Column(Modifier.clip(RoundedCornerShape(if (ModernLook) 16.dp else 0.dp)).groupRow()) {
            when {
                percent != null -> {
                    Text(stringResource(R.string.speech_model_downloading, percent))
                    LinearProgressIndicator(progress = { percent / 100f }, Modifier.fillMaxWidth().padding(vertical = 8.dp), color = Secondary)
                    TextButton(onClick = { vm.cancelSpeechModel() }) { Text(stringResource(R.string.cancel)) }
                }
                speech.installed -> {
                    Text(stringResource(R.string.speech_model_ready))
                    TextButton(onClick = { confirmDelete = true }) { Text(stringResource(R.string.speech_model_delete)) }
                }
                else -> {
                    speech.error?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error) }
                    Text(stringResource(R.string.speech_model_missing))
                    TextButton(onClick = { vm.downloadSpeechModel() }) { Text(stringResource(R.string.speech_model_download)) }
                }
            }
        }
        if (LivePreview.available(context)) {
            SwitchRow(stringResource(R.string.live_preview), s.livePreview, stringResource(R.string.live_preview_note)) { v -> vm.updateSettings { it.copy(livePreview = v) } }
            if (s.livePreview && Build.VERSION.SDK_INT >= 33 && LivePreview.androidHears(context)) PreviewLanguage(s.previewLanguage) { code -> vm.updateSettings { it.copy(previewLanguage = code) } }
        }
    }
    if (confirmDelete) {
        AlertDialog(
            onDismissRequest = { confirmDelete = false },
            title = { Text(stringResource(R.string.speech_model_delete)) },
            text = { Text(stringResource(R.string.speech_model_delete_ask)) },
            confirmButton = { TextButton(onClick = { confirmDelete = false; vm.deleteSpeechModel() }) { Text(stringResource(R.string.speech_model_delete)) } },
            dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text(stringResource(R.string.cancel)) } },
        )
    }
}

/** In which language Android's recognizer writes the live preview, and its pack for that. (The speech model finds the language itself.) */
@RequiresApi(33)
@Composable
private fun PreviewLanguage(setting: String, onSelect: (String) -> Unit) {
    val context = LocalContext.current
    val phone = remember { LivePreview.languageTag(context, "auto") }
    val name = Locale.forLanguageTag(phone).getDisplayLanguage(LocalConfiguration.current.locales[0])
    Choice(
        stringResource(R.string.preview_language), setting,
        listOf("auto" to stringResource(R.string.preview_language_phone, name), "en" to languageName("en"), "de" to languageName("de")),
        onSelect = onSelect,
    )
    val tag = remember(setting) { LivePreview.languageTag(context, setting) }
    val pack by LanguagePack.pack.collectAsState()
    // Again and again: a pack that Android loads by itself, or that was loaded in its settings, arrives without a word.
    // Only while the page is on screen: each look starts Android's recognizer.
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(tag, lifecycle) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { while (true) { LanguagePack.check(context, tag); delay(5000) } }
    }
    pack?.takeIf { it.tag == tag }?.let { LanguagePackLine(it) }
}

/** Google Drive sync, a page of its own. */
@Composable
fun SyncSettings(vm: MainViewModel) = Page { DriveSection(vm) }

/** The access of every provider that the settings need right now, one below the other. Stored keys of the others stay. */
@Composable
private fun ProviderAccess(state: UiState, vm: MainViewModel, use: CloudUse) {
    var help by rememberSaveable { mutableStateOf(false) }
    SectionLabel(stringResource(R.string.provider_access))
    LinkText(stringResource(R.string.key_help)) { help = true }
    for (provider in use.providers) key(provider) {
        ProviderKey(state, vm, provider, speech = use.cloudSpeech && provider == use.provider, titles = use.titles && provider == use.textProvider)
    }
    if (help) ApiKeyHelpDialog { help = false }
}

/** Address (own server only), key and the models of [provider] for what it does: transcribe ([speech]), write [titles], or both. */
@Composable
private fun ProviderKey(state: UiState, vm: MainViewModel, provider: ApiProvider, speech: Boolean, titles: Boolean) {
    val s = state.settings
    val saved = provider in state.keys
    var key by remember(provider, saved) { mutableStateOf(KeyField.atStart(saved)) }   // the real key is never shown, only that one is stored
    Column(Modifier.padding(top = 8.dp), verticalArrangement = Arrangement.spacedBy(if (ModernLook) 8.dp else 12.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(provider.displayName, Modifier.weight(1f).semantics { heading() }, style = MaterialTheme.typography.titleMedium)
            Text(
                listOfNotNull(R.string.cloud_transcription.takeIf { speech }, R.string.cloud_titles.takeIf { titles }).map { stringResource(it) }.joinToString(", "),
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        if (provider == ApiProvider.CUSTOM) {
            OutlinedTextField(s.customUrl, { v -> vm.updateSettings { it.copy(customUrl = v) } }, label = { Text(stringResource(R.string.endpoint)) }, singleLine = true, modifier = Modifier.fillMaxWidth())
        }
        val keyLine = KeyField.state(saved, key)
        val rejected = keyLine == KeyField.State.Saved && state.keyStates[provider] == KeyState.Rejected
        OutlinedTextField(
            value = key, onValueChange = { key = KeyField.edited(key, it) }, singleLine = true, visualTransformation = PasswordVisualTransformation(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),   // no suggestions, and the keyboard does not learn the key
            label = { Text(stringResource(R.string.api_key)) },
            isError = rejected,
            supportingText = {
                Text(
                    when {
                        rejected -> stringResource(R.string.key_rejected, provider.displayName)
                        keyLine == KeyField.State.Pending -> stringResource(R.string.key_pending)
                        keyLine == KeyField.State.Saved -> stringResource(R.string.key_saved)
                        else -> stringResource(R.string.key_none)
                    },
                )
            },
            // Left empty, a stored key stays: show it again.
            modifier = Modifier.fillMaxWidth().onFocusChanged { if (!it.isFocused && key.isEmpty()) key = KeyField.atStart(saved) },
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = { vm.saveKey(provider, key); key = KeyField.PLACEHOLDER }, enabled = KeyField.isNew(key)) { Text(stringResource(R.string.save_key)) }
            if (saved) OutlinedButton(onClick = { vm.saveKey(provider, "") }) { Text(stringResource(R.string.remove_key)) }
        }
        val listed = state.models[provider].orEmpty()
        if (speech) {
            ModelChoice(stringResource(R.string.transcribe_model), s.transcribeModels[provider].orEmpty(), provider, listed, transcription = true) { v ->
                vm.updateSettings { it.copy(transcribeModels = it.transcribeModels.with(provider, v)) }
            }
        }
        if (titles) {
            ModelChoice(stringResource(R.string.text_model), s.textModels[provider].orEmpty(), provider, listed, transcription = false) { v ->
                vm.updateSettings { it.copy(textModels = it.textModels.with(provider, v)) }
            }
        }
    }
}

private fun Map<ApiProvider, String>.with(provider: ApiProvider, model: String) = if (model.isEmpty()) this - provider else this + (provider to model)

/**
 * The model for one task: the provider's default first, then what the provider lists for this key (the built-in list
 * until that answer is there), and the stored model if it is none of them. An own server without a list keeps a text field.
 */
@Composable
private fun ModelChoice(label: String, selected: String, provider: ApiProvider, listed: List<String>, transcription: Boolean, onSelect: (String) -> Unit) {
    val models = remember(provider, listed, transcription) {
        ModelCatalog.pick(listed, provider, transcription).ifEmpty { ModelCatalog.known(provider, transcription) }
    }
    val default = if (transcription) provider.transcribeModel else provider.textModel
    if (models.isEmpty()) {
        OutlinedTextField(selected, { v -> onSelect(v.trim()) }, singleLine = true, modifier = Modifier.fillMaxWidth(), label = { Text(label) }, placeholder = { Text(default) })
        return
    }
    val byProvider = stringResource(R.string.model_provider_default)   // the provider picks the model itself
    val options = listOf("" to if (default.isEmpty()) byProvider else stringResource(R.string.model_default, default)) +
        (listOfNotNull(selected.takeIf { it.isNotEmpty() && it !in models }) + models).filter { it != default }.map { it to it }
    // The pill shows the plain model name; the menu says which one is the default.
    Choice(label, if (selected == default) "" else selected, options, selectedText = selected.ifEmpty { default.ifEmpty { byProvider } }, onSelect = onSelect)
}

/** The "Recently deleted" folder: restore a recording or remove it for good. */
@Composable
fun TrashScreen(state: UiState, vm: MainViewModel) {
    val context = LocalContext.current
    val locale = LocalConfiguration.current.locales[0]
    var emptying by remember { mutableStateOf(false) }
    DisposableEffect(Unit) {
        vm.openTrash()
        onDispose { vm.closeTrash() }
    }
    val trash = state.trash
    val slow = takesLong(trash == null && !state.trashFailed)

    Column(Modifier.fillMaxSize()) {
        if (state.trashFailed) {
            Text(stringResource(if (state.folderLost) R.string.folder_lost else R.string.error_trash_read), Modifier.padding(16.dp), color = MaterialTheme.colorScheme.error)
        } else if (trash == null) {
            if (slow) Text(stringResource(R.string.working), Modifier.padding(16.dp))
        } else if (trash.isEmpty()) {
            Text(stringResource(R.string.trash_empty_state), Modifier.padding(16.dp))
        } else {
            OutlinedButton(onClick = { emptying = true }, Modifier.padding(16.dp)) { Text(stringResource(R.string.empty_trash)) }
            LazyColumn(Modifier.fillMaxSize()) {
                items(trash, key = { it.audio.uri.toString() }) { item ->
                    val deleted = remember(item.deletedAt, locale) {
                        DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
                            .format(Instant.ofEpochMilli(item.deletedAt).atZone(ZoneId.systemDefault()))
                    }
                    ListItem(
                        headlineContent = { Text(item.title, maxLines = 2) },
                        supportingContent = {
                            Column {
                                Text(stringResource(R.string.trash_deleted_on, deleted))
                                Row {
                                    TextButton(onClick = { vm.restore(item) }) { Text(stringResource(R.string.restore)) }
                                    TextButton(onClick = { vm.deleteForever(item) }) { Text(stringResource(R.string.delete_forever)) }
                                }
                            }
                        },
                    )
                    HorizontalDivider()
                }
            }
        }
    }
    if (emptying) {
        AlertDialog(
            onDismissRequest = { emptying = false },
            title = { Text(stringResource(R.string.empty_trash)) },
            text = { Text(stringResource(R.string.empty_trash_confirm)) },
            confirmButton = { TextButton(onClick = { emptying = false; vm.emptyTrash() }) { Text(stringResource(R.string.delete_forever)) } },
            dismissButton = { TextButton(onClick = { emptying = false }) { Text(stringResource(R.string.cancel)) } },
        )
    }
}

@Composable
internal fun Page(content: @Composable () -> Unit) {
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(if (ModernLook) 8.dp else 12.dp),
    ) { content() }
}

@Composable
private fun Note(text: Int) = Text(stringResource(text), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)

/** The look and the touch area of a setting that is one row: a card in the modern look, else as wide as the page. [tap] makes all of it react. */
@Composable
internal fun Modifier.settingRow(enabled: Boolean, tap: Modifier): Modifier {
    val row = if (ModernLook) fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(MaterialTheme.colorScheme.surfaceContainer) else fillMaxWidth()
    val inner = if (ModernLook) Modifier.padding(horizontal = 16.dp, vertical = 12.dp) else Modifier.heightIn(min = 48.dp)
    return row.then(tap).alpha(if (enabled) 1f else DISABLED).then(inner)
}

/** A setting that is on or off; the whole row switches, the text as well. */
@Composable
fun SwitchRow(label: String, checked: Boolean, supporting: String? = null, enabled: Boolean = true, onChange: (Boolean) -> Unit) {
    Row(
        Modifier.settingRow(enabled, Modifier.toggleable(checked, enabled = enabled, role = Role.Switch, onValueChange = onChange)),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Column(Modifier.weight(1f).padding(end = 12.dp)) {
            Text(label)
            if (supporting != null) Text(supporting, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        // The color of what is tapped; the knob takes the color of the page.
        Switch(checked, null, enabled = enabled, colors = SwitchDefaults.colors(checkedTrackColor = Primary, checkedThumbColor = MaterialTheme.colorScheme.surface))
    }
}

/** How faint a setting is drawn while it has no effect. */
private const val DISABLED = 0.45f

/**
 * A whole number in the look of [Choice]: minus and plus at the ends, the number in between can also be typed.
 * Empty or out of [range] while typing changes nothing; leaving the field shows the stored value again.
 * With [commitOnLeave] a typed number is taken only when the field is left or the keyboard's Done is pressed.
 */
@Composable
private fun NumberPill(value: Int, range: IntRange, label: String, commitOnLeave: Boolean = false, onChange: (Int) -> Unit) {
    val colors = MaterialTheme.colorScheme
    var text by remember(value) { mutableStateOf(value.toString()) }
    var focused by remember { mutableStateOf(false) }
    val focus = LocalFocusManager.current
    Surface(
        shape = ButtonShape,
        color = colors.surfaceContainerHigh,
        border = BorderStroke(1.dp, if (focused) colors.primary else colors.outlineVariant),
    ) {
        Row(Modifier.height(40.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = { onChange((value - 1).coerceIn(range)) }, enabled = value > range.first, modifier = Modifier.size(40.dp)) {
                Icon(Icons.Filled.Remove, stringResource(R.string.decrease), Modifier.size(18.dp))
            }
            BasicTextField(
                value = text,
                onValueChange = { v ->
                    text = v.filter { it.isDigit() }.take(range.last.toString().length)
                    if (!commitOnLeave) text.toIntOrNull()?.takeIf { it in range }?.let(onChange)
                },
                modifier = Modifier.width(48.dp)
                    .onFocusChanged { f ->
                        val left = focused && !f.isFocused
                        focused = f.isFocused
                        if (!f.isFocused) {
                            // With commitOnLeave a typed number counts only now, as a whole ("14" is not first "1").
                            val typed = text.toIntOrNull()?.coerceIn(range)
                            text = value.toString()
                            if (commitOnLeave && left && typed != null && typed != value) onChange(typed)
                        }
                    }
                    .semantics { contentDescription = label },
                singleLine = true,
                textStyle = MaterialTheme.typography.bodyLarge.copy(color = colors.onSurface, textAlign = TextAlign.Center),
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number, imeAction = if (commitOnLeave) ImeAction.Done else ImeAction.Default),
                keyboardActions = KeyboardActions(onDone = { focus.clearFocus() }),
                cursorBrush = SolidColor(colors.primary),
            )
            IconButton(onClick = { onChange((value + 1).coerceIn(range)) }, enabled = value < range.last, modifier = Modifier.size(40.dp)) {
                Icon(Icons.Filled.Add, stringResource(R.string.increase), Modifier.size(18.dp))
            }
        }
    }
}

/**
 * One setting with a few fixed [options] (id to label): the label on the left, like a switch row, and the current value in a
 * pill on the right; a tap anywhere in the row opens the list under the pill. Without a [label] it is the pill alone.
 */
@Composable
fun Choice(
    label: String?,
    selected: String,
    options: List<Pair<String, String>>,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    /** What the pill shows, when shorter than the option's label in the menu. */
    selectedText: String? = null,
    onSelect: (String) -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    val current = selectedText ?: options.firstOrNull { it.first == selected }?.second ?: selected
    val colors = MaterialTheme.colorScheme
    val opens = Modifier.clickable(enabled = enabled, role = Role.DropdownList) { open = true }
        .semantics { if (label != null) contentDescription = "$label: $current" }
    Row(
        if (label == null) modifier.alpha(if (enabled) 1f else DISABLED) else modifier.settingRow(enabled, opens),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (label != null) Text(label, Modifier.weight(1f).padding(end = 12.dp))
        Box {
            Surface(
                modifier = Modifier.widthIn(max = 220.dp).then(if (label == null) Modifier.minimumInteractiveComponentSize().clip(ButtonShape).then(opens) else Modifier),
                shape = ButtonShape,
                color = colors.surfaceContainerHigh,
                border = BorderStroke(1.dp, if (open) colors.primary else colors.outlineVariant),
            ) {
                Row(Modifier.heightIn(min = 40.dp).padding(start = 16.dp, end = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(current, Modifier.weight(1f, fill = false), maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)
                    Icon(
                        Icons.Filled.KeyboardArrowDown, null,
                        Modifier.padding(start = 4.dp).size(20.dp).rotate(if (open) 180f else 0f),
                        tint = if (open) colors.primary else colors.onSurfaceVariant,
                    )
                }
            }
            DropdownMenu(
                expanded = open,
                onDismissRequest = { open = false },
                shape = RoundedCornerShape(14.dp),
                containerColor = colors.surfaceContainerHigh,
                border = BorderStroke(1.dp, colors.outlineVariant),
            ) {
                options.forEach { (id, text) ->
                    val chosen = id == selected
                    DropdownMenuItem(
                        text = { Text(text, color = if (chosen) colors.primary else colors.onSurface, fontWeight = if (chosen) FontWeight.SemiBold else FontWeight.Normal) },
                        trailingIcon = { if (chosen) Icon(Icons.Filled.Check, null, Modifier.size(18.dp), tint = colors.primary) },
                        onClick = { open = false; onSelect(id) },
                    )
                }
            }
        }
    }
}

@Composable
private fun unitName(u: String) = when (u) {
    "weeks" -> stringResource(R.string.unit_weeks)
    "months" -> stringResource(R.string.unit_months)
    "years" -> stringResource(R.string.unit_years)
    else -> stringResource(R.string.unit_days)
}

@Composable
private fun languageName(code: String) = when (code) {
    "en" -> stringResource(R.string.lang_en)
    "de" -> stringResource(R.string.lang_de)
    else -> stringResource(R.string.lang_auto)
}
