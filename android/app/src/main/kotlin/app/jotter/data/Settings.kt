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
) {
    val folderSet get() = folderUri.isNotEmpty()
}

/** Plain settings in SharedPreferences. Never holds an API key. */
class SettingsStore(context: Context) {
    private val prefs: SharedPreferences = context.getSharedPreferences("jotter_settings", Context.MODE_PRIVATE)

    fun load() = JotterSettings(
        folderUri = prefs.getString("folderUri", "") ?: "",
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
    )

    fun save(s: JotterSettings) {
        prefs.edit()
            .putString("folderUri", s.folderUri)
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
