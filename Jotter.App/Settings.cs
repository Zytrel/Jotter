using System.IO;
using System.Text.Json;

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
