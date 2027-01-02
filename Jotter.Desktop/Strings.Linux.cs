namespace Jotter.Desktop;

/// <summary>What the Linux app says in other words: no Windows in it, "Trash" as its desktops call it, no updates by itself.</summary>
public static partial class Strings
{
    /// <summary>Set once by the Linux app, before anything is shown.</summary>
    public static bool ForLinux { get; set; }

    static readonly Dictionary<string, (string En, string De)> Linux = new()
    {
        ["MicrophoneDefault"] = ("System default ({0})", "Systemstandard ({0})"),
        ["MicrophoneDefaultOnly"] = ("System default", "Systemstandard"),
        ["MicrophoneNone"] = ("System default (none connected)", "Systemstandard (keins angeschlossen)"),
        ["MicrophoneMissing"] = ("“{0}” is not available. Recording with the default microphone of the system.", "„{0}“ ist nicht verfügbar. Aufgenommen wird mit dem Standardmikrofon des Systems."),
        ["RecordFailed"] = ("Recording could not be started. Is a microphone connected and chosen in the sound settings of your desktop?",
            "Die Aufnahme konnte nicht gestartet werden. Ist ein Mikrofon angeschlossen und in den Klangeinstellungen deines Desktops ausgewählt?"),
        ["DeleteOldNote"] = ("Older recordings and their transcripts move to the trash. Starred recordings are kept.", T["DeleteOldNote"].de),
        ["DeleteOldNoteDrive"] = ("Older recordings and their transcripts move to the trash and to the trash of Google Drive, on all your devices. The period is the same on all devices. Starred recordings are kept.", T["DeleteOldNoteDrive"].de),
        ["DeleteOldAskLocal"] = ("They move to the trash now, together with their transcripts.", T["DeleteOldAskLocal"].de),
        ["DeleteOldAskDrive"] = ("They move to the trash and to the trash of Google Drive now, together with their transcripts. This applies to all your devices.", T["DeleteOldAskDrive"].de),
        ["DeleteConfirm"] = ("Move \"{0}\" to the trash?", T["DeleteConfirm"].de),
        ["DeleteYes"] = ("Move to trash", T["DeleteYes"].de),
        ["ConfirmDelete"] = ("Ask before moving a note to the trash", T["ConfirmDelete"].de),
        ["RunAtStartup"] = ("Run at login", "Beim Anmelden starten"),
        ["ApiFallbackNote"] = ("Keys are stored encrypted, the key for that lies in your keyring. They are never written to the log. Only https endpoints are allowed (http only for localhost). If an API call fails, Jotter uses the local model and shows a warning.",
            "Schlüssel werden verschlüsselt gespeichert, der Schlüssel dafür liegt in deinem Schlüsselbund. Sie werden nie ins Log geschrieben. Nur https-Endpunkte sind erlaubt (http nur für localhost). Schlägt ein API-Aufruf fehl, nutzt Jotter das lokale Modell und zeigt eine Warnung."),
        ["Tip.Key"] = ("Secret key (API key) from the provider's website. It is stored encrypted, protected by your keyring, and never written to the log. Leave the field empty to keep the saved key.",
            "Geheimer Schlüssel (API-Key) von der Webseite des Anbieters. Er wird verschlüsselt gespeichert, geschützt durch deinen Schlüsselbund, und nie ins Log geschrieben. Feld leer lassen, um den gespeicherten Schlüssel zu behalten."),
        ["WelcomeAlpha"] = ("Jotter is an alpha version. It renames and normalizes (overwrites) recordings in this folder and removes those without speech, so please back up a folder that already holds recordings. It also looks for new versions once a day (Settings > Updates).",
            "Jotter ist eine Alpha-Version. Die App benennt Aufnahmen in diesem Ordner um, normalisiert sie (überschreibt sie dabei) und entfernt Aufnahmen ohne Sprache. Sichere deshalb einen Ordner, in dem schon Aufnahmen liegen. Außerdem sucht sie einmal täglich nach neuen Versionen (Einstellungen > Updates)."),
        ["AlphaNotice"] = ("Jotter is an alpha version.\n\nIt renames, normalizes (overwrites) and deletes recordings in your audio folder automatically. Please back up your audio folder before you use it.\n\nJotter looks for new versions once a day. You can switch this off under Settings > Updates.",
            "Jotter ist eine Alpha-Version.\n\nDie App benennt Aufnahmen in deinem Audio-Ordner automatisch um, normalisiert sie (überschreibt sie dabei) und löscht Aufnahmen ohne Sprache. Bitte sichere deinen Audio-Ordner, bevor du sie benutzt.\n\nJotter sucht einmal täglich nach neuen Versionen. Das lässt sich unter Einstellungen > Updates abschalten."),
        ["NoKeyring"] = ("There is no keyring, or it is locked (GNOME Keyring, KWallet or KeePassXC). Without one Jotter keeps API keys and the Google sign-in only until it closes.",
            "Es gibt keinen Schlüsselbund, oder er ist gesperrt (GNOME-Schlüsselbund, KWallet oder KeePassXC). Ohne ihn behält Jotter API-Schlüssel und Google-Anmeldung nur, bis es beendet wird."),
        ["TextCut"] = ("Cut", "Ausschneiden"),
        ["TextCopy"] = ("Copy", "Kopieren"),
        ["TextPaste"] = ("Paste", "Einfügen"),
    };
}
