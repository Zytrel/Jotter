namespace Jotter.App;

/// <summary>Minimal English/German UI localization. English is the default.</summary>
public static class Strings
{
    public static string Language { get; set; } = "en";

    static readonly Dictionary<string, (string en, string de)> T = new()
    {
        ["Busy"] = ("Processing is running, please wait.", "Verarbeitung läuft, bitte warten."),
        ["PlayIcon"] = ("▶  Play", "▶  Abspielen"),
        ["StopIcon"] = ("■  Stop", "■  Stopp"),
        ["RenameIcon"] = ("✎  Rename", "✎  Umbenennen"),
        ["DeleteIcon"] = ("🗑  Delete", "🗑  Löschen"),
        ["ListHeader"] = ("Date / Time · Title", "Datum / Uhrzeit · Titel"),
        ["FolderLabel"] = ("Folder: {0}", "Ordner: {0}"),
        ["NoteCount"] = ("{0} Notes", "{0} Notes"),
        ["Processing"] = ("Processing:", "Verarbeitung:"),
        ["Ready"] = ("ready", "bereit"),
        ["Normalized"] = ("Volume normalized", "Lautstärke normalisiert"),
        ["FolderMissing"] = ("Folder not found. Please select your audio folder.", "Ordner nicht gefunden. Bitte wähle deinen Audio-Ordner."),
        ["NoNew"] = ("No new recordings.", "Keine neuen Aufnahmen."),
        ["ProcessingFile"] = ("Processing {0}/{1}: {2} (the first run downloads the Whisper model)", "Verarbeite {0}/{1}: {2} (der erste Start lädt das Whisper-Modell)"),
        ["Error"] = ("Error with {0}: {1}", "Fehler bei {0}: {1}"),
        ["Rename"] = ("Rename", "Umbenennen"),
        ["Delete"] = ("Delete", "Löschen"),
        ["Settings"] = ("Settings", "Einstellungen"),
        ["UiLanguage"] = ("Interface language", "Sprache der Oberfläche"),
        ["AudioFolder"] = ("Audio folder", "Audio-Ordner"),
        ["Browse"] = ("Browse…", "Durchsuchen…"),
        ["MinimizeToTray"] = ("Minimize to tray", "In den Infobereich minimieren"),
        ["CloseToTray"] = ("Keep running in the tray when closed", "Beim Schließen im Infobereich weiterlaufen"),
        ["Ok"] = ("OK", "OK"),
        ["Cancel"] = ("Cancel", "Abbrechen"),
        ["TrayOpen"] = ("Open", "Öffnen"),
        ["TrayExit"] = ("Exit", "Beenden"),
        ["Theme"] = ("Design", "Design"),
        ["ThemeDark"] = ("Dark", "Dunkel"),
        ["ThemeLight"] = ("Light", "Hell"),
        ["ThemeSystem"] = ("Follow system", "System folgen"),
        ["UseLlm"] = ("Local AI for titles and corrections (about 2 GB download once)", "Lokale KI für Titel und Korrekturen (einmalig ca. 2 GB Download)"),
        ["Done"] = ("{0} recording(s) processed.", "{0} Aufnahme(n) verarbeitet."),
        ["RenamePrompt"] = ("New name (without extension):", "Neuer Name (ohne Endung):"),
        ["NameExists"] = ("A note with this name already exists.", "Name existiert bereits."),
        ["DeleteConfirm"] = ("Permanently delete \"{0}\"?", "„{0}“ endgültig löschen?"),
        ["SpeechLanguage"] = ("Speech recognition language", "Sprache der Erkennung"),
        ["Auto"] = ("Auto-detect", "Automatisch"),
    };

    public static string Get(string key, params object[] args)
    {
        var (en, de) = T[key];
        var s = Language == "de" ? de : en;
        return args.Length == 0 ? s : string.Format(s, args);
    }
}
