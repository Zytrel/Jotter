package app.jotter.data

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import app.jotter.core.ApiEndpoint
import app.jotter.core.ApiProvider
import app.jotter.core.AppColors
import app.jotter.core.BackupPrune
import app.jotter.core.CloudChoice
import app.jotter.core.CloudUse
import app.jotter.core.KeyField
import app.jotter.speech.LocalSpeech

data class JotterSettings(
    /** Persisted tree URI of the audio folder (Storage Access Framework); the app's own storage ([AppStorage]) by default. */
    val folderUri: String = "",
    /** Transcribe with the cloud service, unless [onDevice] is on. With both off the app only records, plays and syncs. */
    val useCloud: Boolean = false,
    /** Transcribe on this phone with the speech model. */
    val onDevice: Boolean = false,
    /** With [onDevice]: recordings of two minutes or more go to the cloud service (see [CloudUse]). */
    val cloudLong: Boolean = false,
    /** A cloud service writes the titles, also of recordings transcribed on the phone; off = rule-based titles only. */
    val cloudTitles: Boolean = false,
    /** Show what is being said while recording (Android's recognizer, checked by the speech model when it is there). */
    val livePreview: Boolean = false,
    /** The language Android's recognizer writes the live preview in: "auto" (that of the phone) or an ISO 639-1 code. */
    val previewLanguage: String = "auto",
    /** Who transcribes, and who writes the titles (and repairs capitals); each may be another provider with its own key. */
    val provider: ApiProvider = ApiProvider.GROQ,
    val textProvider: ApiProvider = ApiProvider.GROQ,
    val customUrl: String = "",
    /** The models chosen per provider; a provider without an entry uses its default. */
    val transcribeModels: Map<ApiProvider, String> = emptyMap(),
    val textModels: Map<ApiProvider, String> = emptyMap(),
    /** "auto" or an ISO 639-1 code. */
    val language: String = "auto",
    /** Copy a recording to the Backup folder before the app edits or deletes it (default on). */
    val backupOriginals: Boolean = true,
    /**
     * With backups on and Google Drive in use: the untouched original of an edited recording is also kept on Drive (as a version
     * of its file), and originals kept there by other devices are fetched into the Backup folder, so Restore works on every
     * device. On by default.
     */
    val originalsInDrive: Boolean = true,
    /** Delete backups older than [backupPruneValue] [backupPruneUnit] (permanent). Off by default: backups are kept forever. */
    val backupPrune: Boolean = false,
    val backupPruneValue: Int = 90,
    /** "days", "weeks" or "months". */
    val backupPruneUnit: String = "days",

    // Tuning
    /** What the microphone is set up for: picks the source and with it the device's processing (see [MicPreset]). */
    val micPreset: MicPreset = MicPreset.Voice,
    /** Sample rate in Hz, one of [SAMPLE_RATES]. Set by a [SoundQuality] level or on its own. */
    val sampleRate: Int = SoundQuality.Medium.sampleRate,
    /** Encoder bitrate in bits per second, one of [BIT_RATES]. Set by a [SoundQuality] level or on its own. */
    val bitRate: Int = SoundQuality.Medium.bitRate,

    // Processing of new recordings: off by default on the phone (it is slow there); each step can also be run by hand from the note view
    /** Turn down short thumps (record button, knocks) before normalizing and trimming. */
    val declickAudio: Boolean = false,
    /** Bring the volume to an even level. */
    val normalizeAudio: Boolean = false,
    /** Take steady background noise out of new recordings. */
    val denoiseAudio: Boolean = false,
    /** Cut silence at the start and end. */
    val trimSilence: Boolean = false,

    // Files
    /** Deleted recordings go to the "Recently deleted" folder first. */
    val trash: Boolean = true,
    val trashDays: Int = 30,
    /** Ask before a note is deleted by hand. "Don't ask again" in that question switches this off. */
    val confirmDelete: Boolean = true,
    /** Remove recordings older than [deleteOldValue] [deleteOldUnit] (starred ones stay). Shared between the devices through Drive ([app.jotter.core.OldRule]). */
    val deleteOld: Boolean = false,
    val deleteOldValue: Int = 1,
    /** One of [app.jotter.core.OldRecordings.UNITS]; 1 day to 3 years in all. */
    val deleteOldUnit: String = app.jotter.core.OldRecordings.YEARS,
    /** When the user last changed the three values above (epoch millis); 0 = never on this phone. */
    val deleteOldAt: Long = 0,
    /** Keep a ".nomedia" file in the audio folder so gallery and music apps skip it. */
    val hideFromMedia: Boolean = true,

    // UI
    /** The look of the app: one of [app.jotter.core.AppTheme.ALL] (follow the system, light, dark or [colors]). */
    val theme: String = app.jotter.core.AppTheme.SYSTEM,
    /** How the screens are built: one of [app.jotter.core.AppLook.ALL]. */
    val look: String = app.jotter.core.AppLook.CLASSIC,
    /** The colors of the theme "Custom". */
    val colors: AppColors = AppColors(),
    /** Leave out longer silences while a recording plays ([app.jotter.core.SilenceSkip]); the file stays as it is. */
    val skipSilence: Boolean = false,

    // Advanced and troubleshooting
    /** Dim the screen while recording or playing. */
    val dimScreen: Boolean = false,
    /** Warn when a recording picks up no sound or comes out shorter than it ran. */
    val audioLossCheck: Boolean = true,
    val backgroundPlayback: Boolean = true,
    /** Mute calls and notifications while recording (Do Not Disturb, or vibrate without that access). */
    val silenceDevice: Boolean = false,
    val pauseOnCall: Boolean = true,
    /** Ask other apps to pause their audio while a recording plays. */
    val pauseOthersPlaying: Boolean = true,
    /** Ask other apps to pause their audio while recording. */
    val pauseOthersRecording: Boolean = false,
    // Updates (see [app.jotter.update.AppUpdater]); the same options and defaults as in the Windows app
    /** Look once a day whether there is a newer version. */
    val checkForUpdates: Boolean = true,
    val updateChannel: app.jotter.core.ReleaseChannel = app.jotter.core.ReleaseChannel.Release,
    /** Install a found version without asking, where Android allows it. */
    val autoUpdate: Boolean = true,
    /** Say so when a new version was found. */
    val updatePopup: Boolean = true,
    /** How often the app looks at Google Drive while it is on screen, in minutes; 0 = only when asked (see [app.jotter.core.DrivePolls]). */
    val drivePollOpen: Int = app.jotter.core.DrivePolls.OPEN_DEFAULT,
    /** How often it syncs with Google Drive in the background, in minutes; 0 = not at all. */
    val drivePollBackground: Int = app.jotter.core.DrivePolls.BACKGROUND_DEFAULT,
    /** Every transcript also as a Google Doc on Drive. Shared between the devices ([app.jotter.core.DocsRule]). */
    val driveDocs: Boolean = false,
    /** When the user last changed [driveDocs] on any device (epoch millis); 0 = never. */
    val driveDocsAt: Long = 0,
    /** With the change of [driveDocsAt] the docs were to be deleted: kept here until a sync has brought it to Drive. */
    val driveDocsTrash: Boolean = false,
) {
    val folderSet get() = folderUri.isNotEmpty()

    /** What goes to which cloud service. */
    val cloud get() = CloudUse(CloudUse.way(onDevice, useCloud), cloudLong, cloudTitles, provider, textProvider)

    /** The live preview belongs to the transcription on the phone: only there it can be switched on and off. */
    val previews get() = livePreview && cloud.phoneSpeech

    /** Whether a new recording gets any audio edit by itself (Settings, Processing). */
    val editsAudio get() = declickAudio || denoiseAudio || normalizeAudio || trimSilence

    /** Originals go to Drive (and come from there) only when they are kept here too. */
    val keepsOriginalsInDrive get() = backupOriginals && originalsInDrive

    /** These settings with what the devices share through Drive as [stored] has it, unless it was changed here later. */
    fun withShared(stored: JotterSettings): JotterSettings {
        val s = if (stored.deleteOldAt < deleteOldAt) this
        else copy(deleteOld = stored.deleteOld, deleteOldValue = stored.deleteOldValue, deleteOldUnit = stored.deleteOldUnit, deleteOldAt = stored.deleteOldAt)
        return if (stored.driveDocsAt < driveDocsAt) s else s.copy(driveDocs = stored.driveDocs, driveDocsAt = stored.driveDocsAt, driveDocsTrash = stored.driveDocsTrash)
    }

    /** The level whose sample rate and bitrate are set, or null when the two were adjusted by hand ("Custom"). */
    val quality get() = SoundQuality.entries.firstOrNull { it.sampleRate == sampleRate && it.bitRate == bitRate }
}

/**
 * What the microphone records for. MediaRecorder cannot attach the audio effects itself, so each preset picks the source whose
 * processing the platform applies: speech tuning with noise handling, a far-field setup with gain control, or the raw signal.
 */
enum class MicPreset(val id: String) {
    /** Close speech: the voice recognition source (tuned for speech, noise handling on most devices). */
    Voice("voice"),
    /** Speakers further away: the camcorder source (far-field microphones and automatic gain on most devices). */
    Meeting("meeting"),
    /** Music and ambience: the unprocessed source where the device offers it, otherwise the plain microphone. */
    Music("music");

    companion object {
        fun fromId(id: String?) = entries.firstOrNull { it.id == id }
    }
}

val SAMPLE_RATES = listOf(16_000, 22_050, 32_000, 44_100, 48_000)
val BIT_RATES = listOf(24_000, 32_000, 48_000, 64_000, 96_000, 128_000, 160_000, 192_000)

/** Quick picks for the sample rate and the AAC bitrate of a recording (mono); both can also be set on their own. */
enum class SoundQuality(val id: String, val sampleRate: Int, val bitRate: Int) {
    High("high", 48_000, 160_000),
    Medium("medium", 44_100, 128_000),
    Low("low", 32_000, 96_000);

    companion object {
        fun fromId(id: String?) = entries.firstOrNull { it.id == id }
    }
}

/** Generation of the [SoundQuality] levels in the stored settings: 2 since Low has 96 instead of 64 kbps. */
private const val LEVELS = 2

/** Plain settings in SharedPreferences. Never holds an API key. */
class SettingsStore(private val context: Context) {
    private val prefs: SharedPreferences = context.getSharedPreferences("jotter_settings", Context.MODE_PRIVATE)

    fun load(): JotterSettings = load(CloudChoice.read { prefs.getString(it, null) })

    private fun load(cloud: CloudChoice) = JotterSettings(
        folderUri = prefs.getString("folderUri", "").orEmpty().ifEmpty { AppStorage.uri(context) },
        useCloud = prefs.getBoolean("useCloud", false),
        onDevice = CloudUse.onDevice(prefs.getBoolean("onDevice", false), prefs.getBoolean("useCloud", false), longBefore = prefs.getBoolean("cloudLong", false) && LocalSpeech.supported),
        cloudLong = (storedSwitch("phoneCloudLong") ?: prefs.getBoolean("cloudLong", false)) && LocalSpeech.supported,   // the short ones need the speech model
        cloudTitles = CloudUse.titles(storedSwitch("cloudTitles"), prefs.getBoolean("useCloud", false), storedSwitch("aiTitles")),
        livePreview = prefs.getBoolean("livePreview", false),
        previewLanguage = prefs.getString("previewLanguage", "auto") ?: "auto",
        provider = cloud.provider,
        textProvider = cloud.textProvider,
        customUrl = prefs.getString("customUrl", "") ?: "",
        transcribeModels = cloud.transcribeModels,
        textModels = cloud.textModels,
        language = prefs.getString("language", "auto") ?: "auto",
        backupOriginals = prefs.getBoolean("backupOriginals", true),
        originalsInDrive = prefs.getBoolean("originalsInDrive", true),
        backupPrune = prefs.getBoolean("backupPrune", false),
        backupPruneValue = prefs.getInt("backupPruneValue", 90).coerceAtLeast(1),
        backupPruneUnit = prefs.getString("backupPruneUnit", "days")?.takeIf { it in BackupPrune.UNITS } ?: "days",
        micPreset = MicPreset.fromId(prefs.getString("micPreset", null)) ?: legacyPreset(),
        // Stored values stay as they are; without them a recording starts at the Medium level.
        sampleRate = prefs.getInt("sampleRate", SoundQuality.Medium.sampleRate).takeIf { it in SAMPLE_RATES } ?: SoundQuality.Medium.sampleRate,
        bitRate = if (hadOldLow()) SoundQuality.Low.bitRate
        else prefs.getInt("bitRate", SoundQuality.Medium.bitRate).takeIf { it in BIT_RATES } ?: SoundQuality.Medium.bitRate,
        declickAudio = prefs.getBoolean("declickAudio", false),
        normalizeAudio = prefs.getBoolean("normalizeAudio", false),
        denoiseAudio = prefs.getBoolean("denoiseAudio", false),
        trimSilence = prefs.getBoolean("trimSilence", false),
        trash = prefs.getBoolean("trash", true),
        trashDays = prefs.getInt("trashDays", 30).coerceIn(1, 365),
        confirmDelete = prefs.getBoolean("confirmDelete", true),
        deleteOld = prefs.getBoolean("deleteOld", false) && app.jotter.core.OldRecordings.isValid(prefs.getInt("deleteOldValue", 1), prefs.getString("deleteOldUnit", null) ?: app.jotter.core.OldRecordings.YEARS),
        deleteOldUnit = prefs.getString("deleteOldUnit", null)?.takeIf { it in app.jotter.core.OldRecordings.UNITS } ?: app.jotter.core.OldRecordings.YEARS,
        deleteOldValue = app.jotter.core.OldRecordings.clamp(prefs.getInt("deleteOldValue", 1), prefs.getString("deleteOldUnit", null)?.takeIf { it in app.jotter.core.OldRecordings.UNITS } ?: app.jotter.core.OldRecordings.YEARS),
        deleteOldAt = prefs.getLong("deleteOldAt", 0),
        hideFromMedia = prefs.getBoolean("hideFromMedia", true),
        // The app was dark only before it had a theme: whoever has settings from then keeps the dark look until they choose.
        theme = app.jotter.core.AppTheme.stored(prefs.getString("theme", null), hadSettings = prefs.all.isNotEmpty()),
        look = app.jotter.core.AppLook.stored(prefs.getString("look", null)),
        colors = AppColors.stored(storedColor("primaryColor"), storedColor("secondaryColor"), storedColor("backgroundColor")),
        skipSilence = prefs.getBoolean("skipSilence", false),
        dimScreen = prefs.getBoolean("dimScreen", false),
        audioLossCheck = prefs.getBoolean("audioLossCheck", true),
        backgroundPlayback = prefs.getBoolean("backgroundPlayback", true),
        silenceDevice = prefs.getBoolean("silenceDevice", false),
        pauseOnCall = prefs.getBoolean("pauseOnCall", true),
        pauseOthersPlaying = prefs.getBoolean("pauseOthersPlaying", true),
        pauseOthersRecording = prefs.getBoolean("pauseOthersRecording", false),
        checkForUpdates = prefs.getBoolean("checkForUpdates", true),
        updateChannel = app.jotter.core.ReleaseChannel.fromId(prefs.getString("updateChannel", null)),
        autoUpdate = prefs.getBoolean("autoUpdate", true),
        updatePopup = prefs.getBoolean("updatePopup", true),
        drivePollOpen = app.jotter.core.DrivePolls.open(prefs.getInt("drivePollOpen", app.jotter.core.DrivePolls.OPEN_DEFAULT)),
        drivePollBackground = app.jotter.core.DrivePolls.background(prefs.getInt("drivePollBackground", app.jotter.core.DrivePolls.BACKGROUND_DEFAULT)),
        driveDocs = prefs.getBoolean("driveDocs", false),
        driveDocsAt = prefs.getLong("driveDocsAt", 0),
        driveDocsTrash = prefs.getBoolean("driveDocsTrash", false),
    )

    private fun storedSwitch(name: String) = if (prefs.contains(name)) prefs.getBoolean(name, false) else null
    private fun storedColor(name: String) = if (prefs.contains(name)) prefs.getInt(name, 0) else null

    /** Set to Low while that level still was 32 kHz with 64 kbps: it stays Low and takes the new bitrate, instead of turning into "Custom". */
    private fun hadOldLow() = prefs.getInt("levels", 1) < LEVELS && prefs.getInt("sampleRate", 0) == 32_000 && prefs.getInt("bitRate", 0) == 64_000

    /** Before the presets there were a source list and two effect switches: the nearest preset to what was set. */
    private fun legacyPreset() = when (prefs.getString("micSource", "mic")) {
        "unprocessed" -> MicPreset.Music
        "camcorder" -> MicPreset.Meeting
        else -> MicPreset.Voice
    }

    fun save(s: JotterSettings) {
        prefs.edit()
            .putString("folderUri", s.folderUri)
            .putBoolean("useCloud", s.useCloud)
            .putBoolean("onDevice", s.onDevice)
            .putBoolean("phoneCloudLong", s.cloudLong)
            .remove("cloudLong")   // the same switch while it also stood below the cloud service
            .putBoolean("cloudTitles", s.cloudTitles)
            .remove("aiTitles")   // "Titles from the provider" until 1.3.0
            .putBoolean("livePreview", s.livePreview)
            .putString("previewLanguage", s.previewLanguage)
            .apply { CloudChoice(s.provider, s.textProvider, s.transcribeModels, s.textModels).write().forEach { (name, value) -> putString(name, value) } }   // null removes
            .putString("customUrl", s.customUrl)
            .putString("language", s.language)
            .putBoolean("backupOriginals", s.backupOriginals)
            .putBoolean("originalsInDrive", s.originalsInDrive)
            .putBoolean("backupPrune", s.backupPrune)
            .putInt("backupPruneValue", s.backupPruneValue)
            .putString("backupPruneUnit", s.backupPruneUnit)
            .putString("micPreset", s.micPreset.id)
            .putInt("sampleRate", s.sampleRate)
            .putInt("bitRate", s.bitRate)
            .putInt("levels", LEVELS)
            .remove("format")   // recordings were AAC or Opus once; they are always .m4a now
            .putBoolean("declickAudio", s.declickAudio)
            .putBoolean("normalizeAudio", s.normalizeAudio)
            .putBoolean("denoiseAudio", s.denoiseAudio)
            .putBoolean("trimSilence", s.trimSilence)
            .putBoolean("trash", s.trash)
            .putInt("trashDays", s.trashDays)
            .putBoolean("confirmDelete", s.confirmDelete)
            .putBoolean("deleteOld", s.deleteOld)
            .putInt("deleteOldValue", s.deleteOldValue)
            .putString("deleteOldUnit", s.deleteOldUnit)
            .putLong("deleteOldAt", s.deleteOldAt)
            .putBoolean("hideFromMedia", s.hideFromMedia)
            .putString("theme", s.theme)
            .putString("look", s.look)
            .putInt("primaryColor", s.colors.primary)
            .putInt("secondaryColor", s.colors.secondary)
            .apply { s.colors.background?.let { putInt("backgroundColor", it) } }
            .putBoolean("skipSilence", s.skipSilence)
            .putBoolean("dimScreen", s.dimScreen)
            .putBoolean("audioLossCheck", s.audioLossCheck)
            .putBoolean("backgroundPlayback", s.backgroundPlayback)
            .putBoolean("silenceDevice", s.silenceDevice)
            .putBoolean("pauseOnCall", s.pauseOnCall)
            .putBoolean("pauseOthersPlaying", s.pauseOthersPlaying)
            .putBoolean("pauseOthersRecording", s.pauseOthersRecording)
            .putBoolean("checkForUpdates", s.checkForUpdates)
            .putString("updateChannel", s.updateChannel.id)
            .putBoolean("autoUpdate", s.autoUpdate)
            .putBoolean("updatePopup", s.updatePopup)
            .putInt("drivePollOpen", s.drivePollOpen)
            .putInt("drivePollBackground", s.drivePollBackground)
            .putBoolean("driveDocs", s.driveDocs)
            .putLong("driveDocsAt", s.driveDocsAt)
            .putBoolean("driveDocsTrash", s.driveDocsTrash)
            .apply()
    }
}

/** API keys, encrypted with a key held in the Android Keystore (EncryptedSharedPreferences, AES-256). */
class SecretStore(context: Context) {
    private val prefs: SharedPreferences = EncryptedSharedPreferences.create(
        context,
        "jotter_secrets",
        MasterKey.Builder(context).setKeyScheme(MasterKey.KeyScheme.AES256_GCM).build(),
        EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
        EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
    )

    fun hasKey(provider: ApiProvider) = !prefs.getString(name(provider), null).isNullOrEmpty()
    fun key(provider: ApiProvider): String = prefs.getString(name(provider), "") ?: ""
    fun setKey(provider: ApiProvider, key: String) {
        val clean = KeyField.clean(key)
        prefs.edit().apply { if (clean.isEmpty()) remove(name(provider)) else putString(name(provider), clean) }.apply()
    }

    private fun name(p: ApiProvider) = "key_" + p.id
}

/** Address, key and models for [provider]: the one for the task, or the one whose access is being set up. */
fun JotterSettings.endpoint(secrets: SecretStore, provider: ApiProvider): ApiEndpoint = ApiEndpoint(
    baseUrl = if (provider == ApiProvider.CUSTOM) customUrl else provider.defaultUrl,
    key = secrets.key(provider),
    transcribeModel = transcribeModels[provider] ?: provider.transcribeModel,
    textModel = textModels[provider] ?: provider.textModel,
    provider = provider,
)
