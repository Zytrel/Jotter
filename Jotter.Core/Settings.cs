using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jotter.Core;

public class Settings
{
    /// <summary>Audio folder. Empty on a fresh install: nothing is scanned or processed until the user chooses one. An existing settings file keeps its folder.</summary>
    public string Folder { get; set; } = "";
    /// <summary>UI language: "en" (default) or "de".</summary>
    public string UiLanguage { get; set; } = "en";
    /// <summary>Whisper language code ("auto", "en", "de", ...).</summary>
    public string SpeechLanguage { get; set; } = "auto";

    /// <summary>Use the local LLM (about 2 GB download on first use) for titles and corrections; off = rule-based titles only.</summary>
    public bool UseLlm { get; set; } = true;
    /// <summary>Whisper model: "auto" (chosen from the video memory of the graphics card), "tiny", "base", "small", "medium", "large-v3-turbo", "large-v3" or "parakeet-v3".</summary>
    public string WhisperModel { get; set; } = "auto";
    /// <summary>"auto" (GPU, CPU if the GPU fails or hangs), "gpu" or "cpu".</summary>
    public string WhisperDevice { get; set; } = "auto";
    /// <summary>Transcribe notes again whose unedited transcript is from a weaker model or an online service (see StrongerRedo in Jotter.Local). Off by default.</summary>
    public bool RetranscribeStronger { get; set; }
    /// <summary>Graphics card hangs in a row while the device is "auto"; the second one sets it to "cpu".</summary>
    public int GpuHangs { get; set; }
    /// <summary>
    /// Measured on this PC, average seconds of one request to the local text model: on the CPU, on the graphics card, and the
    /// first one on the card with loading. 0 = not measured yet. See <see cref="CardTimings"/>.
    /// </summary>
    public double TextCpuSeconds { get; set; }
    public double TextCardSeconds { get; set; }
    public double TextCardLoadSeconds { get; set; }
    /// <summary>When an online (API) backend fails: "ask" (default) before using the local model, "always" use it, "never" use it (the recording stays queued for Retry).</summary>
    public string FallbackMode { get; set; } = "ask";
    /// <summary>Ask at startup (at most once a day) whether newer versions of the downloaded models exist.</summary>
    public bool CheckModelUpdates { get; set; } = true;
    public DateTime LastModelCheck { get; set; } = DateTime.MinValue;
    /// <summary>Update offers the user declined with "don't ask again", as "file|tag".</summary>
    public List<string> IgnoredModelUpdates { get; set; } = new();
    /// <summary>Look at the GitHub releases (one GET, at most once a day) for a newer Jotter version. On by default.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Download and install a found update by itself (Release builds only). On by default; can be switched off in the settings.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Which versions count as updates: "release" (default), "beta" (betas and releases) or "alpha" (every version). See ReleaseChannels.</summary>
    public string UpdateChannel { get; set; } = ReleaseChannels.Release;
    /// <summary>The former switch for pre-releases, only read once by the v7 migration.</summary>
    public bool UpdatePrereleases { get; set; } = false;
    /// <summary>Show a popup when a new version is found. "Don't show again" in the popup switches this off (the hint in the settings and the tray stays).</summary>
    public bool UpdatePopup { get; set; } = true;
    /// <summary>Version tag the user dismissed with "Don't show again" for that version only.</summary>
    public string DismissedUpdate { get; set; } = "";
    public DateTime LastUpdateCheck { get; set; } = DateTime.MinValue;
    /// <summary>The newer release found by the last check (kept so the hint survives a restart); null when up to date.</summary>
    public UpdateInfo? PendingUpdate { get; set; }
    /// <summary>Optional cloud/API backends. Off by default; everything runs locally unless enabled here.</summary>
    public ApiSettings Api { get; set; } = new();
    /// <summary>Optional Google Drive folder as the source of the recordings (and the place for results).</summary>
    public DriveSettings Drive { get; set; } = new();
    /// <summary>One of <see cref="AppTheme.All"/>: "dark" (default), "light", "system" (follows Windows), a theme in colors or "custom".</summary>
    public string Theme { get; set; } = "dark";
    /// <summary>The colors of the theme "Custom" as #RRGGBB, kept while another theme is chosen; empty until they are first set.</summary>
    public string PrimaryColor { get; set; } = "";
    public string SecondaryColor { get; set; } = "";
    public string BackgroundColor { get; set; } = "";
    [JsonIgnore] public AppColors Colors
    {
        get => AppColors.Stored(PrimaryColor, SecondaryColor, BackgroundColor);
        set
        {
            if (value == Colors) return;
            (PrimaryColor, SecondaryColor) = (ColorMath.Hex(value.Primary), ColorMath.Hex(value.Secondary));
            BackgroundColor = value.Background is { } page ? ColorMath.Hex(page) : "";
        }
    }
    /// <summary>The theme in colors that was left with the button in the header (sun, moon): the next click on it leads back. Empty: none.</summary>
    public string LeftTheme { get; set; } = "";
    /// <summary>How the window is built: "classic" or "modern" (the look of the Android fork of Fabloan). Goes with every theme.</summary>
    public string Look { get; set; } = "classic";
    /// <summary>What closing the window (X) does: "exit", "tray" (hide in the tray, inactive) or "background" (hide in the tray and keep processing new files).</summary>
    public string CloseAction { get; set; } = "tray";
    /// <summary>Closing the window (X) while recordings are processed and CloseAction is "tray": "ask" (default), "tray" (always move to the tray and finish them) or "stay" (always keep the window open). Set by "Don't ask again" in that dialog or in the settings.</summary>
    public string CloseWhileBusy { get; set; } = "ask";
    /// <summary>Ask before a note is moved to the Recycle Bin. "Don't ask again" in that question switches this off.</summary>
    public bool ConfirmDelete { get; set; } = true;
    /// <summary>Width of the note list in pixels (the divider can be dragged).</summary>
    public double ListWidth { get; set; } = 340;
    /// <summary>Bring new recordings to an even volume (replaces the file; the backup keeps the original). On by default, as before.</summary>
    public bool NormalizeAudio { get; set; } = true;
    /// <summary>Cut silence at the start and end of new recordings. On by default.</summary>
    public bool TrimSilence { get; set; } = true;
    /// <summary>Turn down short thumps (record button, knocks) whenever a recording is normalized or trimmed. On by default.</summary>
    public bool DeclickAudio { get; set; } = true;
    /// <summary>Turn down steady background noise (hiss, hum, fans) in new recordings. Off by default, as in the Android app.</summary>
    public bool DenoiseAudio { get; set; }
    /// <summary>Leave out longer silences while a recording plays (<see cref="SilenceSkip"/>); the file stays as it is. Off by default.</summary>
    public bool SkipSilence { get; set; }
    /// <summary>The microphone recordings are made with: its id, and its name for when it is not connected. Empty = the one Windows uses by default.</summary>
    public string Microphone { get; set; } = "";
    public string MicrophoneName { get; set; } = "";
    /// <summary>Sound of recordings made on this PC, see <see cref="RecordingFormat"/>. The sound quality in the settings sets both.</summary>
    public int RecordSampleRate { get; set; } = RecordingFormat.DefaultSampleRate;
    public int RecordBitRate { get; set; } = RecordingFormat.DefaultBitRate;
    /// <summary>Start hidden in the tray instead of showing the window (every start, not only the Windows autostart). Only applies while the tray is enabled (CloseAction is not "exit").</summary>
    public bool StartInTray { get; set; } = false;
    /// <summary>Copy each recording to the backup folder before Jotter normalizes (replaces) or deletes it. On by default.</summary>
    public bool BackupOriginals { get; set; } = true;
    /// <summary>
    /// With backups on and Google Drive in use: the untouched original of an edited recording is also kept on Drive (as a version
    /// of its file), and originals kept there by other devices are fetched into the backup folder, so Restore works on every
    /// device. On by default.
    /// </summary>
    public bool OriginalsInDrive { get; set; } = true;
    /// <summary>Backup folder; empty = a "Backup" subfolder of the audio folder.</summary>
    public string BackupFolder { get; set; } = "";
    /// <summary>Delete backups older than BackupPruneValue BackupPruneUnit (permanent). Off by default: backups are kept forever.</summary>
    public bool BackupPrune { get; set; } = false;
    public int BackupPruneValue { get; set; } = 90;
    /// <summary>"days", "weeks" or "months".</summary>
    public string BackupPruneUnit { get; set; } = "days";
    /// <summary>Move notes older than DeleteOldValue DeleteOldUnit to the trash (starred ones stay). Off by default. Shared between the devices through Drive (<see cref="OldRule"/>).</summary>
    public bool DeleteOld { get; set; } = false;
    public int DeleteOldValue { get; set; } = 1;
    /// <summary>"days", "weeks", "months" or "years"; 1 day to 3 years in all.</summary>
    public string DeleteOldUnit { get; set; } = OldRecordings.Years;
    /// <summary>When the user last changed the three values above (Unix milliseconds); 0 = never on this PC.</summary>
    public long DeleteOldAt { get; set; }
    /// <summary>True once the "this is an alpha, back up your folder" notice was shown (only on the very first start).</summary>
    public bool AlphaNoticeShown { get; set; }
    /// <summary>Settings file generation; used to apply changed defaults once to existing files.</summary>
    public int Version { get; set; } = CurrentVersion;
    public const int CurrentVersion = 8;
    /// <summary>Process new recordings automatically. Off on a fresh install (the user switches it on); existing settings files keep the old behaviour (on) through the v5 migration.</summary>
    public bool AutoTranscribe { get; set; } = false;

    // (Whisper code, English label, German label)
    public static readonly (string Code, string En, string De)[] SpeechLanguages =
        [("auto", "Auto-detect", "Automatisch"), ("en", "English", "Englisch"), ("de", "German", "Deutsch")];

    /// <summary>Debug and Release builds keep separate settings (and log) so they never overwrite each other. Downloaded models stay shared (they are large).</summary>
    public const string ConfigName =
#if DEBUG
        "Debug";
#else
        "Release";
#endif

    static readonly string LegacyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jotter", "settings.json");
    // Release keeps the original location; Debug uses a subfolder.
    internal static string PathOnDisk { get; } = ConfigName == "Debug"
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jotter", "Debug", "settings.json")
        : LegacyPath;

    /// <summary>Log file of this build configuration.</summary>
    public static string LogPath { get; } = ConfigName == "Debug"
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "Debug", "jotter.log")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "jotter.log");

    /// <summary>Downloaded local models, shared by the Debug and Release builds.</summary>
    public static string ModelsDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "models");

    /// <summary>First start of the Debug build: take over the existing settings once (folder, theme, DPAPI-protected API keys), so nothing is lost.</summary>
    static void MigrateOnce()
    {
        try
        {
            if (PathOnDisk == LegacyPath || File.Exists(PathOnDisk) || !File.Exists(LegacyPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(PathOnDisk)!);
            File.Copy(LegacyPath, PathOnDisk);
            Log.Info("Debug build: copied the existing settings once to " + PathOnDisk);
        }
        catch (Exception ex) { Log.Error("Copying the existing settings failed", ex); }
    }

    /// <param name="autostartEnabled">Platform hook for the v4 migration (was "run at startup" on?); the Windows app passes its registry check.</param>
    public static Settings Load(Func<bool>? autostartEnabled = null)
    {
        MigrateOnce();
        try
        {
            if (File.Exists(PathOnDisk))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathOnDisk)) ?? new();
                var migrated = s.Migrate(autostartEnabled); var reconciled = s.Drive.ReconcileClient() | s.Drive.DropUnreadableToken();
                if (migrated || reconciled) { try { s.Save(); } catch { } }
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

    /// <summary>Applies changed defaults once to a settings file written by an older version. Returns true when something changed.</summary>
    public bool Migrate(Func<bool>? autostartEnabled = null)
    {
        var old = Version;
        if (Version < 3) { CloseAction = "tray"; Version = 3; }   // v3: tray options became one choice; default is hiding in the tray
        if (Version < 4) { StartInTray = autostartEnabled?.Invoke() ?? false; Version = 4; }   // v4: separate option; keeps the old behaviour (hidden start) for people who had autostart on
        if (Version < 5) { AutoTranscribe = true; Version = 5; }   // v5: auto-transcribe became a saved switch (off on a fresh install); people who already used Jotter had it always on
        if (Version < 6) { Api.ForgetRetiredOpenAiModels(); Version = 6; }   // v6: OpenAI retires gpt-4o-mini, gpt-4.1-mini (2027-01-14) and whisper-1, gpt-4o(-mini)-transcribe (2027-02-26)
        if (Version < 7) { if (UpdatePrereleases) UpdateChannel = ReleaseChannels.Alpha; Version = 7; }   // v7: the pre-release switch became the release channel
        if (Version < 8) { if (Api.LongOnly) Api.TranscribeEnabled = true; Version = 8; }   // v8: "long recordings only" became a part of the online transcription; before, it was on by itself
        return Version != old;
    }

    public void Save() => SaveTo(PathOnDisk);

    /// <summary>Writes the settings to another file than the app's own (tests).</summary>
    public void SaveTo(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        AtomicFile.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));   // a crash mid-write must not wipe the settings
    }
}

/// <summary>One provider block: optional overrides of the defaults plus the encrypted key (see ISecretStore). Empty values mean "use the default".</summary>
public class ProviderConfig
{
    public string Endpoint { get; set; } = "";
    public string TranscribeModel { get; set; } = "";
    public string TextModel { get; set; } = "";
    public string KeyProtected { get; set; } = "";

    [JsonIgnore] public string Key { get => SecretStores.Current.Unprotect(KeyProtected); set => KeyProtected = SecretStores.Current.Protect(value); }
    public ProviderConfig Clone() => (ProviderConfig)MemberwiseClone();
}

/// <summary>API backend settings: which provider serves which task, and one config block per provider. Keys are never stored in plain text.</summary>
public class ApiSettings
{
    public bool TranscribeEnabled { get; set; }
    public string TranscribeProvider { get; set; } = "groq";
    /// <summary>
    /// The switch "Use Cloud for long recordings (>2m) only": <see cref="TranscribeProvider"/> gets the recordings from 2 minutes on
    /// and the local model does the others. Kept while <see cref="TranscribeEnabled"/> is off, but it only counts while that is on:
    /// ask <see cref="SendsLongOnly"/>. Off by default.
    /// </summary>
    public bool LongOnly { get; set; }
    /// <summary>The online service transcribes the long recordings, the local speech model the others (<see cref="CloudUse"/>).</summary>
    [JsonIgnore] public bool SendsLongOnly => TranscribeEnabled && LongOnly;
    /// <summary>The online service transcribes every recording; the local speech model only stands in for it.</summary>
    [JsonIgnore] public bool TranscribesAll => TranscribeEnabled && !LongOnly;
    public bool TextEnabled { get; set; }
    public string TextProvider { get; set; } = "groq";
    public Dictionary<string, ProviderConfig> Providers { get; set; } = new();

    /// <summary>For the log: which providers have a stored key (never the key itself).</summary>
    public string KeySummary()
    {
        var ids = Providers.Where(kv => kv.Value.KeyProtected.Length > 0).Select(kv => kv.Key).ToList();
        return ids.Count == 0 ? "no keys stored" : "keys stored for " + string.Join(", ", ids);
    }

    /// <summary>OpenAI models that OpenAI switches off (January and February 2027); a setting naming one goes back to the default (their successors).</summary>
    public static readonly string[] RetiredOpenAiModels = ["gpt-4o-mini", "gpt-4.1-mini", "whisper-1", "gpt-4o-transcribe", "gpt-4o-mini-transcribe"];

    /// <summary>Clears an OpenAI model that was chosen by hand but is being retired, so the current default is used. True if something changed.</summary>
    public bool ForgetRetiredOpenAiModels()
    {
        if (!Providers.TryGetValue("openai", out var c)) return false;
        static bool Retired(string m) => RetiredOpenAiModels.Any(r => m.Trim().StartsWith(r, StringComparison.OrdinalIgnoreCase) && (m.Trim().Length == r.Length || m.Trim()[r.Length] == '-'));
        var changed = false;
        if (Retired(c.TranscribeModel)) { Log.Info($"OpenAI transcription model '{c.TranscribeModel}' is being retired by OpenAI: using the default from now on"); c.TranscribeModel = ""; changed = true; }
        if (Retired(c.TextModel)) { Log.Info($"OpenAI text model '{c.TextModel}' is being retired by OpenAI: using the default from now on"); c.TextModel = ""; changed = true; }
        return changed;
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
/// Google Drive connection. With it switched on, the local audio folder is synced both ways with the folder "Jotter" in My Drive
/// (the same one the Android app uploads to): recordings already in it are uploaded once, new Drive files are downloaded. Scope is drive.file, so no other Drive folder is visible.
/// The sign-in (refresh) token and a user-supplied client secret are DPAPI-encrypted, like the API keys.
/// </summary>
public class DriveSettings
{
    public bool Enabled { get; set; }
    public string ClientId { get; set; } = "";
    public string ClientSecretProtected { get; set; } = "";
    public string RefreshTokenProtected { get; set; } = "";
    /// <summary>The client id the refresh token was issued for: a token only works with its own client.</summary>
    public string TokenClientId { get; set; } = "";
    /// <summary>The stored sign-in was rejected by Google or belonged to another client and was dropped: shown as "Sign-in expired" until the user signs in again.</summary>
    public bool ReauthNeeded { get; set; }
    /// <summary>The one-time notice about <see cref="ReauthNeeded"/> was shown.</summary>
    public bool ReauthNoticed { get; set; }
    /// <summary>Name of the Drive folder in My Drive; fixed, the same name the Android app uses.</summary>
    public const string FolderName = "Jotter";
    /// <summary>Drive id of that folder (found or created at sign-in) and its display path.</summary>
    public string FolderId { get; set; } = "";
    public string FolderPath { get; set; } = "";
    /// <summary>Account shown after signing in (informational).</summary>
    public string AccountHint { get; set; } = "";
    /// <summary>How often Jotter looks at Drive while its window is open, in minutes; 0 = only when asked (one of <see cref="PollOpenChoices"/>).</summary>
    public int PollOpenMinutes { get; set; } = DefaultPollMinutes;
    /// <summary>The same while the window is hidden in the tray, active or inactive; 0 = not at all (one of <see cref="PollTrayChoices"/>).</summary>
    public int PollTrayMinutes { get; set; } = DefaultPollMinutes;

    /// <summary>Every transcript also as a Google Doc on Drive. Off by default. Shared between the devices (<see cref="DocsRule"/>).</summary>
    public bool Docs { get; set; }
    /// <summary>When the user last changed <see cref="Docs"/> on any device (Unix milliseconds); 0 = never.</summary>
    public long DocsAt { get; set; }
    /// <summary>With the change of <see cref="DocsAt"/> the docs were to be deleted: kept here until a sync has brought it to Drive.</summary>
    public bool DocsTrash { get; set; }

    /// <summary>The audio folder and the Drive folder of the last sync that went through; "" = none yet.</summary>
    public string LastSynced { get; set; } = "";
    /// <summary>What <see cref="LastSynced"/> is for this audio folder.</summary>
    public string SyncKey(string audioFolder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(audioFolder)) + "|" + FolderId;
    /// <summary>Another audio folder than this one was synced last (see <see cref="DriveSync.FolderChanged"/>).</summary>
    public bool IsOtherFolder(string audioFolder) => LastSynced.Length > 0 && !LastSynced.Equals(SyncKey(audioFolder), StringComparison.OrdinalIgnoreCase);

    public const int DefaultPollMinutes = 2;
    /// <summary>What the settings offer, in their order; 0 is "Manual only" and "Off".</summary>
    public static readonly IReadOnlyList<int> PollOpenChoices = [1, 2, 5, 10, 0];
    public static readonly IReadOnlyList<int> PollTrayChoices = [2, 5, 15, 30, 60, 0];
    /// <summary>The minutes to look by: a value the settings do not offer (a settings file edited by hand) counts as the default.</summary>
    public static int PollMinutes(int stored, IReadOnlyList<int> choices) => choices.Contains(stored) ? stored : DefaultPollMinutes;
    /// <summary>How often to look at Drive by the clock right now, in minutes; 0 = not by the clock (Drive is off, or the setting says so).</summary>
    public int PollMinutesFor(bool windowOpen) => !Usable ? 0 : windowOpen ? PollMinutes(PollOpenMinutes, PollOpenChoices) : PollMinutes(PollTrayMinutes, PollTrayChoices);

    [JsonIgnore] public string ClientSecret { get => SecretStores.Current.Unprotect(ClientSecretProtected); set => ClientSecretProtected = SecretStores.Current.Protect(value); }
    [JsonIgnore] public string RefreshToken { get => SecretStores.Current.Unprotect(RefreshTokenProtected); set => RefreshTokenProtected = SecretStores.Current.Protect(value); }
    [JsonIgnore] public bool SignedIn => RefreshTokenProtected.Length > 0;
    /// <summary>The client in use: an own one entered under "Advanced", else the built-in one.</summary>
    [JsonIgnore] public string EffectiveClientId => ClientId.Length > 0 ? ClientId : GoogleClientConfig.Default.Id;
    [JsonIgnore] public string EffectiveClientSecret => ClientSecretProtected.Length > 0 && ClientSecret.Length > 0 ? ClientSecret : GoogleClientConfig.Default.Secret;
    /// <summary>Ready to sync: switched on, signed in and a folder chosen.</summary>
    [JsonIgnore] public bool Usable => Enabled && SignedIn && FolderId.Length > 0 && EffectiveClientId.Length > 0;


    /// <summary>The built-in client of versions before 1.1.2, whose tokens carry no client id.</summary>
    public const string LegacyBuiltInClientId = "256996675323-dgnuc8rjcrrjalhtkap3gdi2qtpu4mqo.apps.googleusercontent.com";

    /// <summary>
    /// Drops a stored sign-in that belongs to another client than the one in use now (for example after an update that moved to a new Google project):
    /// Google would reject it, so it must not be shown as signed in. The Drive folder of the old project is not visible to the new one and is forgotten too.
    /// Returns true when something changed.
    /// </summary>
    public bool ReconcileClient()
    {
        if (!SignedIn || EffectiveClientId.Length == 0) return false;
        if (TokenClientId.Length == 0) { TokenClientId = ClientId.Length > 0 ? ClientId : LegacyBuiltInClientId; }   // written by an older version
        if (TokenClientId == EffectiveClientId) return false;
        Log.Info("The stored Google sign-in belongs to another client: dropped");
        RefreshTokenProtected = ""; TokenClientId = ""; AccountHint = ""; FolderId = ""; FolderPath = "";
        ReauthNeeded = true; ReauthNoticed = false;
        return true;
    }

    /// <summary>
    /// A stored sign-in that cannot be decrypted here (another Windows account, a damaged value) is no sign-in: it is shown as
    /// expired, so the user signs in again instead of seeing "signed in" while every sync fails. Returns true when something changed.
    /// </summary>
    public bool DropUnreadableToken(ISecretStore? store = null)
    {
        store ??= SecretStores.Current;
        // Without a platform store (the Avalonia app so far) nothing can be read: that says nothing about the sign-in, which
        // stays for the app that wrote it.
        if (RefreshTokenProtected.Length == 0 || !store.CanRead || store.Unprotect(RefreshTokenProtected).Length > 0) return false;
        Log.Info("The stored Google sign-in cannot be read on this account: dropped");
        MarkExpired();
        return true;
    }

    /// <summary>Google rejected the stored sign-in (revoked, expired, wrong client): drop it, keep the folder, ask for a new sign-in.</summary>
    public void MarkExpired()
    {
        RefreshTokenProtected = ""; TokenClientId = ""; AccountHint = "";
        ReauthNeeded = true; ReauthNoticed = false;
    }

    /// <summary>A fresh sign-in with the client <paramref name="clientId"/> succeeded.</summary>
    public void MarkSignedIn(string clientId) { TokenClientId = clientId; ReauthNeeded = false; ReauthNoticed = false; }

    public DriveSettings Clone() => (DriveSettings)MemberwiseClone();
}
