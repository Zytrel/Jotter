namespace Jotter.App;

/// <summary>Minimal English/German UI localization. English is the default.</summary>
public static class Strings
{
    public static string Language { get; set; } = "en";

    static readonly Dictionary<string, (string en, string de)> T = new()
    {
        ["Folder"] = ("Select folder…", "Ordner wählen…"),
        ["Busy"] = ("Processing is running, please wait.", "Verarbeitung läuft, bitte warten."),
        ["Play"] = ("Play", "Abspielen"),
        ["Stop"] = ("Stop", "Stopp"),
        ["Rename"] = ("Rename", "Umbenennen"),
        ["Delete"] = ("Delete", "Löschen"),
        ["FolderMissing"] = ("Folder not found. Please select your audio folder.", "Ordner nicht gefunden. Bitte wähle deinen Audio-Ordner."),
        ["NoNew"] = ("No new recordings.", "Keine neuen Aufnahmen."),
        ["Processing"] = ("Processing {0}/{1}: {2} (the first run downloads the Whisper model)", "Verarbeite {0}/{1}: {2} (der erste Start lädt das Whisper-Modell)"),
        ["Error"] = ("Error with {0}: {1}", "Fehler bei {0}: {1}"),
        ["Done"] = ("{0} recording(s) processed.", "{0} Aufnahme(n) verarbeitet."),
        ["RenamePrompt"] = ("New name (without extension):", "Neuer Name (ohne Endung):"),
        ["NameExists"] = ("A note with this name already exists.", "Name existiert bereits."),
        ["DeleteConfirm"] = ("Permanently delete \"{0}\"?", "„{0}“ endgültig löschen?"),
        ["SpeechLanguage"] = ("Speech:", "Sprache:"),
        ["Auto"] = ("Auto-detect", "Automatisch"),
    };

    public static string Get(string key, params object[] args)
    {
        var (en, de) = T[key];
        var s = Language == "de" ? de : en;
        return args.Length == 0 ? s : string.Format(s, args);
    }
}
