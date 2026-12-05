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
    /// <summary>Optional cloud/API backends. Off by default; everything runs locally unless enabled here.</summary>
    public ApiSettings Api { get; set; } = new();
    /// <summary>Color theme: "dark" (default), "light" or "system" (follows Windows).</summary>
    public string Theme { get; set; } = "dark";
    /// <summary>Hide the window in the notification area when it is minimized.</summary>
    public bool MinimizeToTray { get; set; }
    /// <summary>Hide the window in the notification area instead of exiting when it is closed.</summary>
    public bool CloseToTray { get; set; }

    // (Whisper code, English label, German label)
    public static readonly (string Code, string En, string De)[] SpeechLanguages =
        [("auto", "Auto-detect", "Automatisch"), ("en", "English", "Englisch"), ("de", "German", "Deutsch")];

    static readonly string PathOnDisk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jotter", "settings.json");

    public static Settings Load()
    {
        try { if (File.Exists(PathOnDisk)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathOnDisk)) ?? new(); }
        catch { /* fall back to defaults */ }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOnDisk)!);
        File.WriteAllText(PathOnDisk, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>API backend settings. Keys are stored DPAPI-encrypted and are never written in plain text.</summary>
public class ApiSettings
{
    public bool TranscribeEnabled { get; set; }
    public string TranscribeEndpoint { get; set; } = OpenAiUrl;
    public string TranscribeModel { get; set; } = "whisper-1";
    public string TranscribeKeyProtected { get; set; } = "";

    public bool TextEnabled { get; set; }
    /// <summary>"openai" (OpenAI-compatible, default) or "anthropic".</summary>
    public string TextStyle { get; set; } = "openai";
    public string TextEndpoint { get; set; } = OpenAiUrl;
    public string TextModel { get; set; } = OpenAiTextModel;
    public string TextKeyProtected { get; set; } = "";

    public const string OpenAiUrl = "https://api.openai.com/v1";
    public const string OpenAiTextModel = "gpt-4o-mini";
    public const string AnthropicUrl = "https://api.anthropic.com";
    public const string AnthropicModel = "claude-haiku-5-5";

    [JsonIgnore] public string TranscribeKey { get => SecretStore.Unprotect(TranscribeKeyProtected); set => TranscribeKeyProtected = SecretStore.Protect(value); }
    [JsonIgnore] public string TextKey { get => SecretStore.Unprotect(TextKeyProtected); set => TextKeyProtected = SecretStore.Protect(value); }

    public ApiSettings Clone() => (ApiSettings)MemberwiseClone();
}
