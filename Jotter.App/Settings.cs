using System.IO;
using System.Text.Json;
using Jotter.Core;
using System.Text.Json.Serialization;

namespace Jotter.App;

public class Settings
{
    public string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Documents", "Audio Notes");
    /// <summary>UI language: "en" (default) or "de".</summary>
    public string UiLanguage { get; set; } = "en";
    /// <summary>Whisper language code ("auto", "en", "de", ...).</summary>
    public string SpeechLanguage { get; set; } = "auto";

    /// <summary>Use the local LLM (about 2 GB download on first use) for titles and corrections; off = rule-based titles only.</summary>
    public bool UseLlm { get; set; } = true;
    /// <summary>Whisper model: "auto" (chosen from the video memory of the graphics card), "tiny", "base", "small", "medium" or "large-v3-turbo".</summary>
    public string WhisperModel { get; set; } = "auto";
    /// <summary>"auto" (GPU, CPU if the GPU fails or hangs), "gpu" or "cpu".</summary>
    public string WhisperDevice { get; set; } = "auto";
    /// <summary>When an online (API) backend fails: "ask" (default) before using the local model, "always" use it, "never" use it (the recording stays queued for Retry).</summary>
    public string FallbackMode { get; set; } = "ask";
    /// <summary>Ask at startup (at most once a day) whether newer versions of the downloaded models exist.</summary>
    public bool CheckModelUpdates { get; set; } = true;
    public DateTime LastModelCheck { get; set; } = DateTime.MinValue;
    /// <summary>Update offers the user declined with "don't ask again", as "file|tag".</summary>
    public List<string> IgnoredModelUpdates { get; set; } = new();
    /// <summary>Optional cloud/API backends. Off by default; everything runs locally unless enabled here.</summary>
    public ApiSettings Api { get; set; } = new();
    /// <summary>Optional Google Drive folder as the source of the recordings (and the place for results).</summary>
    public DriveSettings Drive { get; set; } = new();
    /// <summary>Color theme: "dark" (default), "light" or "system" (follows Windows).</summary>
    public string Theme { get; set; } = "dark";
    /// <summary>What closing the window (X) does: "exit", "tray" (hide in the tray, inactive) or "background" (hide in the tray and keep processing new files).</summary>
    public string CloseAction { get; set; } = "tray";
    /// <summary>Settings file generation; used to apply changed defaults once to existing files.</summary>
    public int Version { get; set; } = 3;

    // (Whisper code, English label, German label)
    public static readonly (string Code, string En, string De)[] SpeechLanguages =
        [("auto", "Auto-detect", "Automatisch"), ("en", "English", "Englisch"), ("de", "German", "Deutsch")];

    static readonly string PathOnDisk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jotter", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(PathOnDisk))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathOnDisk)) ?? new();
                if (s.Version < 3) { s.CloseAction = "tray"; s.Version = 3; try { s.Save(); } catch { } }   // v3: tray options became one choice; default is hiding in the tray
                Log.Info("Settings loaded; API: " + s.Api.KeySummary());
                return s;
            }
        }
        catch (Exception ex)
        {
            // Fall back to defaults, but keep the unreadable file: the next save would otherwise overwrite folder and API keys for good.
            Log.Error($"Settings could not be read, using defaults; the old file was kept as {AtomicFile.KeepBrokenCopy(PathOnDisk) ?? "(no copy)"}", ex);
        }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOnDisk)!);
        AtomicFile.WriteAllText(PathOnDisk, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));   // a crash mid-write must not wipe the settings
    }
}

/// <summary>One provider block: optional overrides of the defaults plus the DPAPI-encrypted key. Empty values mean "use the default".</summary>
public class ProviderConfig
{
    public string Endpoint { get; set; } = "";
    public string TranscribeModel { get; set; } = "";
    public string TextModel { get; set; } = "";
    public string KeyProtected { get; set; } = "";

    [JsonIgnore] public string Key { get => SecretStore.Unprotect(KeyProtected); set => KeyProtected = SecretStore.Protect(value); }
    public ProviderConfig Clone() => (ProviderConfig)MemberwiseClone();
}

/// <summary>API backend settings: which provider serves which task, and one config block per provider. Keys are never stored in plain text.</summary>
public class ApiSettings
{
    public bool TranscribeEnabled { get; set; }
    public string TranscribeProvider { get; set; } = "openai";
    public bool TextEnabled { get; set; }
    public string TextProvider { get; set; } = "openai";
    public Dictionary<string, ProviderConfig> Providers { get; set; } = new();

    /// <summary>For the log: which providers have a stored key (never the key itself).</summary>
    public string KeySummary()
    {
        var ids = Providers.Where(kv => kv.Value.KeyProtected.Length > 0).Select(kv => kv.Key).ToList();
        return ids.Count == 0 ? "no keys stored" : "keys stored for " + string.Join(", ", ids);
    }

    public ProviderConfig For(string id) => Providers.TryGetValue(id, out var c) ? c : Providers[id] = new ProviderConfig();

    /// <summary>Effective connection data (defaults filled in) for a provider and task.</summary>
    public Jotter.Core.ApiEndpoint ToEndpoint(string id, bool transcription)
    {
        var info = Jotter.Core.ApiProviders.Get(id);
        var c = For(id);
        var model = transcription ? c.TranscribeModel : c.TextModel;
        if (model.Length == 0) model = transcription ? info.TranscribeModel : info.TextModel;
        return new Jotter.Core.ApiEndpoint(info.Provider, c.Endpoint.Length > 0 ? c.Endpoint : info.DefaultUrl, c.Key, model);
    }

    public ApiSettings Clone()
    {
        var c = (ApiSettings)MemberwiseClone();
        c.Providers = Providers.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
        return c;
    }
}

/// <summary>
/// Google Drive connection. With it switched on, Jotter keeps a local working copy of the chosen Drive folder and syncs it
/// both ways. The client secret and the sign-in (refresh) token are DPAPI-encrypted, like the API keys.
/// </summary>
public class DriveSettings
{
    public bool Enabled { get; set; }
    public string ClientId { get; set; } = "";
    public string ClientSecretProtected { get; set; } = "";
    public string RefreshTokenProtected { get; set; } = "";
    /// <summary>Drive id of the chosen folder ("root" = My Drive) and its display path, e.g. "My Drive / Audio Notes".</summary>
    public string FolderId { get; set; } = "";
    public string FolderPath { get; set; } = "";
    /// <summary>Account shown after signing in (informational).</summary>
    public string AccountHint { get; set; } = "";

    [JsonIgnore] public string ClientSecret { get => SecretStore.Unprotect(ClientSecretProtected); set => ClientSecretProtected = SecretStore.Protect(value); }
    [JsonIgnore] public string RefreshToken { get => SecretStore.Unprotect(RefreshTokenProtected); set => RefreshTokenProtected = SecretStore.Protect(value); }
    [JsonIgnore] public bool SignedIn => RefreshTokenProtected.Length > 0;
    /// <summary>Ready to sync: switched on, signed in and a folder chosen.</summary>
    [JsonIgnore] public bool Usable => Enabled && SignedIn && FolderId.Length > 0 && ClientId.Length > 0;

    /// <summary>Local working copy of the Drive folder (one per folder id).</summary>
    [JsonIgnore] public string CacheDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "drive", new string(FolderId.Where(char.IsLetterOrDigit).ToArray()));

    public DriveSettings Clone() => (DriveSettings)MemberwiseClone();
}
