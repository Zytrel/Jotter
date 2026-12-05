using System.IO;
using System.Text.Json;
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
    /// <summary>Ask at startup (at most once a day) whether newer versions of the downloaded models exist.</summary>
    public bool CheckModelUpdates { get; set; } = true;
    public DateTime LastModelCheck { get; set; } = DateTime.MinValue;
    /// <summary>Update offers the user declined with "don't ask again", as "file|tag".</summary>
    public List<string> IgnoredModelUpdates { get; set; } = new();
    /// <summary>Optional cloud/API backends. Off by default; everything runs locally unless enabled here.</summary>
    public ApiSettings Api { get; set; } = new();
    /// <summary>Color theme: "dark" (default), "light" or "system" (follows Windows).</summary>
    public string Theme { get; set; } = "dark";
    /// <summary>Hide the window in the notification area when it is minimized.</summary>
    public bool MinimizeToTray { get; set; }
    /// <summary>Hide the window in the notification area instead of exiting when it is closed.</summary>
    public bool CloseToTray { get; set; } = true;
    /// <summary>Settings file generation; used to apply changed defaults once to existing files.</summary>
    public int Version { get; set; } = 2;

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
                if (s.Version < 2) { s.CloseToTray = true; s.Version = 2; try { s.Save(); } catch { } }   // v2: closing to the tray is now the default
                return s;
            }
        }
        catch { /* fall back to defaults */ }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOnDisk)!);
        File.WriteAllText(PathOnDisk, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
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
