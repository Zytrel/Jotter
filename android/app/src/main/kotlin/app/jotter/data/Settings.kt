package app.jotter.data

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import app.jotter.core.ApiEndpoint
import app.jotter.core.ApiProvider
import app.jotter.core.BackupPrune

data class JotterSettings(
    /** Persisted tree URI of the audio folder (Storage Access Framework); empty = not chosen. */
    val folderUri: String = "",
    /** Send recordings to the provider for transcription and titles; off = the app only records, plays and syncs. */
    val useCloud: Boolean = true,
    val provider: ApiProvider = ApiProvider.GROQ,
    val customUrl: String = "",
    val transcribeModel: String = "",
    val textModel: String = "",
    /** "auto" or an ISO 639-1 code. */
    val language: String = "auto",
    /** Copy a recording to the Backup folder before the app deletes it (default on). */
    val backupOriginals: Boolean = true,
    /** Delete backups older than [backupPruneValue] [backupPruneUnit] (permanent). Off by default: backups are kept forever. */
    val backupPrune: Boolean = false,
    val backupPruneValue: Int = 90,
    /** "days", "weeks" or "months". */
    val backupPruneUnit: String = "days",
    /** Ask the provider for a title; off = rule-based title only. */
    val aiTitles: Boolean = true,

    // Tuning
    /** What the microphone is set up for: picks the source and with it the device's processing (see [MicPreset]). */
    val micPreset: MicPreset = MicPreset.Voice,
    /** Sample rate and bitrate (see [SoundQuality]). */
    val quality: SoundQuality = SoundQuality.Medium,
    /** "m4a" (AAC) or "ogg" (Opus, Android 10+). */
    val format: String = "m4a",

    // Files
    /** Deleted recordings go to the "Recently deleted" folder first. */
    val trash: Boolean = true,
    val trashDays: Int = 30,
    /** Keep a ".nomedia" file in the audio folder so gallery and music apps skip it. */
    val hideFromMedia: Boolean = false,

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
    /** Use the chosen format even when the device does not list an encoder for it. */
    val forceFormat: Boolean = false,
) {
    val folderSet get() = folderUri.isNotEmpty()
}

val FORMATS = listOf("m4a", "ogg")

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

/** Sample rate and AAC/Opus bitrate of a recording (mono). */
enum class SoundQuality(val id: String, val sampleRate: Int, val bitRate: Int) {
    High("high", 48_000, 128_000),
    Medium("medium", 44_100, 64_000),
    Low("low", 16_000, 32_000);

    companion object {
        fun fromId(id: String?) = entries.firstOrNull { it.id == id }
    }
}

/** Plain settings in SharedPreferences. Never holds an API key. */
class SettingsStore(context: Context) {
    private val prefs: SharedPreferences = context.getSharedPreferences("jotter_settings", Context.MODE_PRIVATE)

    fun load() = JotterSettings(
        folderUri = prefs.getString("folderUri", "") ?: "",
        useCloud = prefs.getBoolean("useCloud", true),
        provider = ApiProvider.fromId(prefs.getString("provider", ApiProvider.GROQ.id) ?: ApiProvider.GROQ.id),
        customUrl = prefs.getString("customUrl", "") ?: "",
        transcribeModel = prefs.getString("transcribeModel", "") ?: "",
        textModel = prefs.getString("textModel", "") ?: "",
        language = prefs.getString("language", "auto") ?: "auto",
        backupOriginals = prefs.getBoolean("backupOriginals", true),
        aiTitles = prefs.getBoolean("aiTitles", true),
        backupPrune = prefs.getBoolean("backupPrune", false),
        backupPruneValue = prefs.getInt("backupPruneValue", 90).coerceAtLeast(1),
        backupPruneUnit = prefs.getString("backupPruneUnit", "days")?.takeIf { it in BackupPrune.UNITS } ?: "days",
        micPreset = MicPreset.fromId(prefs.getString("micPreset", null)) ?: legacyPreset(),
        quality = SoundQuality.fromId(prefs.getString("quality", null)) ?: legacyQuality(),
        format = prefs.getString("format", "m4a")?.takeIf { it in FORMATS } ?: "m4a",
        trash = prefs.getBoolean("trash", true),
        trashDays = prefs.getInt("trashDays", 30).coerceIn(1, 365),
        hideFromMedia = prefs.getBoolean("hideFromMedia", false),
        dimScreen = prefs.getBoolean("dimScreen", false),
        audioLossCheck = prefs.getBoolean("audioLossCheck", true),
        backgroundPlayback = prefs.getBoolean("backgroundPlayback", true),
        silenceDevice = prefs.getBoolean("silenceDevice", false),
        pauseOnCall = prefs.getBoolean("pauseOnCall", true),
        pauseOthersPlaying = prefs.getBoolean("pauseOthersPlaying", true),
        pauseOthersRecording = prefs.getBoolean("pauseOthersRecording", false),
        forceFormat = prefs.getBoolean("forceFormat", false),
    )

    /** Before the presets there were a source list and two effect switches: the nearest preset to what was set. */
    private fun legacyPreset() = when (prefs.getString("micSource", "mic")) {
        "unprocessed" -> MicPreset.Music
        "camcorder" -> MicPreset.Meeting
        else -> MicPreset.Voice
    }

    /** Before the quality levels the sample rate was chosen on its own (bitrate fixed at 64 kbps). */
    private fun legacyQuality() = prefs.getInt("sampleRate", 44_100).let {
        when {
            it >= 48_000 -> SoundQuality.High
            it <= 22_050 -> SoundQuality.Low
            else -> SoundQuality.Medium
        }
    }

    fun save(s: JotterSettings) {
        prefs.edit()
            .putString("folderUri", s.folderUri)
            .putBoolean("useCloud", s.useCloud)
            .putString("provider", s.provider.id)
            .putString("customUrl", s.customUrl)
            .putString("transcribeModel", s.transcribeModel)
            .putString("textModel", s.textModel)
            .putString("language", s.language)
            .putBoolean("backupOriginals", s.backupOriginals)
            .putBoolean("aiTitles", s.aiTitles)
            .putBoolean("backupPrune", s.backupPrune)
            .putInt("backupPruneValue", s.backupPruneValue)
            .putString("backupPruneUnit", s.backupPruneUnit)
            .putString("micPreset", s.micPreset.id)
            .putString("quality", s.quality.id)
            .putString("format", s.format)
            .putBoolean("trash", s.trash)
            .putInt("trashDays", s.trashDays)
            .putBoolean("hideFromMedia", s.hideFromMedia)
            .putBoolean("dimScreen", s.dimScreen)
            .putBoolean("audioLossCheck", s.audioLossCheck)
            .putBoolean("backgroundPlayback", s.backgroundPlayback)
            .putBoolean("silenceDevice", s.silenceDevice)
            .putBoolean("pauseOnCall", s.pauseOnCall)
            .putBoolean("pauseOthersPlaying", s.pauseOthersPlaying)
            .putBoolean("pauseOthersRecording", s.pauseOthersRecording)
            .putBoolean("forceFormat", s.forceFormat)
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
        prefs.edit().apply { if (key.isBlank()) remove(name(provider)) else putString(name(provider), key.trim()) }.apply()
    }

    private fun name(p: ApiProvider) = "key_" + p.id
}

fun JotterSettings.endpoint(secrets: SecretStore): ApiEndpoint = ApiEndpoint(
    baseUrl = if (provider == ApiProvider.CUSTOM) customUrl else provider.defaultUrl,
    key = secrets.key(provider),
    transcribeModel = transcribeModel.ifBlank { provider.transcribeModel },
    textModel = textModel.ifBlank { provider.textModel },
)
