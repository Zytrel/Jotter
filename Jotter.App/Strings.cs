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
        ["Working"] = ("working…", "läuft…"),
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
        ["PhaseDownloadWhisper"] = ("Downloading speech model {0}", "Lade Sprachmodell {0}"),
        ["PhaseDownloadLlm"] = ("Downloading AI model {0}", "Lade KI-Modell {0}"),
        ["PhaseLoading"] = ("Loading model…", "Lade Modell…"),
        ["PhaseTranscribing"] = ("Transcribing {0}/{1}: {2}", "Transkribiere {0}/{1}: {2}"),
        ["PhaseNormalizing"] = ("Normalizing volume {0}/{1}", "Normalisiere Lautstärke {0}/{1}"),
        ["PhaseCorrecting"] = ("Checking unclear passages {0}/{1}", "Prüfe unklare Stellen {0}/{1}"),
        ["PhaseTitling"] = ("Creating title and renaming {0}/{1}", "Erstelle Titel und benenne um {0}/{1}"),
        ["FirstStartHint"] = ("First start: the models are downloaded once. This can take a few minutes, please keep the app open.", "Erster Start: Die Modelle werden einmalig geladen. Das kann einige Minuten dauern, bitte die App geöffnet lassen."),
        ["DoneWithErrors"] = ("Finished with {0} error(s). Last: {1}", "Fertig mit {0} Fehler(n). Zuletzt: {1}"),
        ["OpenLog"] = ("Open log file", "Logdatei öffnen"),
        ["ApiButton"] = ("API (cloud) settings…", "API-Einstellungen (Cloud)…"),
        ["ApiSettings"] = ("API settings", "API-Einstellungen"),
        ["ApiNotice"] = ("Privacy: if you enable an API backend, the audio (transcription) or the transcript text (titles and corrections) is sent to that provider. By default everything stays on this PC.", "Datenschutz: Wenn du ein API-Backend einschaltest, wird das Audio (Transkription) bzw. der Transkripttext (Titel und Korrekturen) an diesen Anbieter gesendet. Standardmäßig bleibt alles auf diesem PC."),
        ["ApiTranscribe"] = ("Use API for transcription (OpenAI-compatible)", "API für die Transkription nutzen (OpenAI-kompatibel)"),
        ["ApiText"] = ("Use API for titles and corrections", "API für Titel und Korrekturen nutzen"),
        ["ApiEndpoint"] = ("Endpoint URL", "Endpunkt-URL"),
        ["ApiModel"] = ("Model name", "Modellname"),
        ["ApiStyle"] = ("Interface", "Schnittstelle"),
        ["ApiStyleOpenAi"] = ("OpenAI-compatible", "OpenAI-kompatibel"),
        ["ApiKey"] = ("API key", "API-Schlüssel"),
        ["ApiKeySaved"] = ("(saved, leave empty to keep)", "(gespeichert, leer lassen zum Behalten)"),
        ["ApiKeyNone"] = ("(not set)", "(nicht gesetzt)"),
        ["ApiRemoveKey"] = ("Remove key", "Schlüssel entfernen"),
        ["ApiFallbackNote"] = ("Keys are stored encrypted for your Windows user and never written to the log. Only https endpoints are allowed (http only for localhost). If an API call fails, Jotter uses the local model and shows a warning.", "Schlüssel werden verschlüsselt für deinen Windows-Benutzer gespeichert und nie ins Log geschrieben. Nur https-Endpunkte sind erlaubt (http nur für localhost). Schlägt ein API-Aufruf fehl, nutzt Jotter das lokale Modell und zeigt eine Warnung."),
        ["ApiConfirm"] = ("Your audio or transcript text will be sent to the API provider you entered. Switch the API backend on?", "Dein Audio bzw. Transkripttext wird an den eingetragenen API-Anbieter gesendet. API-Backend einschalten?"),
        ["RetranscribeIcon"] = ("↻  Re-transcribe", "↻  Neu transkribieren"),
        ["RetranscribeFailed"] = ("Re-transcribe failed: {0}", "Neu transkribieren fehlgeschlagen: {0}"),
        ["DoneWithWarnings"] = ("Finished. Warning: {0}", "Fertig. Warnung: {0}"),
        ["OpenLogLink"] = ("Open log", "Log öffnen"),
        ["RepairQuestion"] = ("The model could not be loaded:\n{0}\n\nReason: {1}\n\nDelete the file (.bin / .gguf) and download it again?", "Das Modell konnte nicht geladen werden:\n{0}\n\nGrund: {1}\n\nDatei (.bin / .gguf) löschen und neu herunterladen?"),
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
