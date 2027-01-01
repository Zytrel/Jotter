using Jotter.Core;
using Jotter.Local;

namespace Jotter.Desktop;

/// <summary>What the settings dialog holds when OK is pressed, as the user left its controls.</summary>
public sealed record SettingsChoices(
    string UiLanguage, string Theme, AppColors Colors, string Look, bool CloseToTray, bool TrayActive, bool StartInTray, string CloseWhileBusy,
    bool ConfirmDelete, bool NormalizeAudio, bool TrimSilence, bool DeclickAudio, bool DenoiseAudio, bool SkipSilence,
    bool BackupOriginals, bool OriginalsInDrive, bool BackupPrune, string BackupPruneValue, string BackupPruneUnit,
    bool DeleteOld, string DeleteOldValue, string DeleteOldUnit,
    string SpeechLanguage, string WhisperModel, string WhisperDevice, bool RetranscribeStronger, bool UseLlm, bool CheckModelUpdates,
    bool CheckForUpdates, string UpdateChannel, bool AutoUpdate, bool UpdatePopup,
    string Microphone, int RecordSampleRate, int RecordBitRate);

/// <summary>Which groups of controls can be used with the switches as they are; the others are greyed out.</summary>
public sealed record SettingsEnabled(bool TrayOptions, bool CloseWhileBusy, bool UpdateOptions, bool AutoUpdate, bool BackupOptions, bool PruneOptions);

/// <summary>
/// The settings dialog without its window: the copy that is edited until OK, what the dropdowns offer, which controls depend on
/// which switch, and how the controls become settings. A window shows it; <see cref="ApiForm"/> and <see cref="DriveForm"/>
/// are its two parts with rules of their own.
/// </summary>
public sealed class SettingsForm
{
    /// <summary>The copy the dialog works on. Folder, backup folder and Google Drive are set on it while the dialog is open, the rest by <see cref="Apply"/>.</summary>
    public Settings Result { get; }

    public SettingsForm(Settings current) => Result = new Settings
    {
        Folder = current.Folder, UiLanguage = current.UiLanguage, SpeechLanguage = current.SpeechLanguage,
        Api = current.Api.Clone(), Drive = current.Drive.Clone(), WhisperModel = current.WhisperModel, CheckModelUpdates = current.CheckModelUpdates,
        FallbackMode = current.FallbackMode, LastModelCheck = current.LastModelCheck, IgnoredModelUpdates = current.IgnoredModelUpdates.ToList(),
        WhisperDevice = current.WhisperDevice, RetranscribeStronger = current.RetranscribeStronger, Theme = AppTheme.Stored(current.Theme), Colors = current.Colors, Look = current.Look, UseLlm = current.UseLlm, CloseAction = current.CloseAction,
        CloseWhileBusy = current.CloseWhileBusy, ConfirmDelete = current.ConfirmDelete, NormalizeAudio = current.NormalizeAudio,
        TrimSilence = current.TrimSilence, DeclickAudio = current.DeclickAudio, DenoiseAudio = current.DenoiseAudio, SkipSilence = current.SkipSilence, StartInTray = current.StartInTray,
        BackupOriginals = current.BackupOriginals, OriginalsInDrive = current.OriginalsInDrive, BackupFolder = current.BackupFolder,
        BackupPrune = current.BackupPrune, BackupPruneValue = current.BackupPruneValue, BackupPruneUnit = current.BackupPruneUnit,
        Microphone = current.Microphone, MicrophoneName = current.MicrophoneName,
        RecordSampleRate = RecordingFormat.ValidSampleRate(current.RecordSampleRate), RecordBitRate = RecordingFormat.ValidBitRate(current.RecordBitRate),
        DeleteOld = current.DeleteOld, DeleteOldValue = current.DeleteOldValue, DeleteOldUnit = current.DeleteOldUnit, DeleteOldAt = current.DeleteOldAt,
        CheckForUpdates = current.CheckForUpdates, AutoUpdate = current.AutoUpdate, UpdateChannel = current.UpdateChannel, UpdatePopup = current.UpdatePopup,
    };

    // ---- What the dropdowns offer: the value that is saved and the text in the current language ----

    public static (string Code, string Label)[] UiLanguages => [("en", "English"), ("de", "Deutsch")];
    public static (string Code, string Label)[] Themes => AppTheme.All.Select(t => (t, ThemeName(t))).ToArray();
    /// <summary>What a theme is called on screen.</summary>
    public static string ThemeName(string theme) => Strings.Get("Theme." + theme);
    /// <summary>Colors to start from in the color picker: cream, gold, white, night blue, wine red, fir green. The same as on Android.</summary>
    public static readonly int[] QuickColors = new[] { "#F1E6CF", "#D9A441", "#FFFFFF", "#1C2A44", "#4E1C28", "#1F3A2E" }.Select(c => ColorMath.Parse(c)!.Value).ToArray();
    public static (string Code, string Label)[] Looks => [("classic", "Classic"), ("modern", "Modern")];
    public static (string Code, string Label)[] CloseWhileBusyChoices => [("ask", Strings.Get("CloseBusyAsk")), ("tray", Strings.Get("CloseBusyTray")), ("stay", Strings.Get("CloseBusyStay"))];
    public static (string Code, string Label)[] Channels => [(ReleaseChannels.Release, "Release"), (ReleaseChannels.Beta, "Beta"), (ReleaseChannels.Alpha, "Alpha")];
    public static (string Code, string Label)[] PruneUnits => BackupPruner.Units.Select(u => (u, Strings.Get("Unit." + u))).ToArray();
    public static (string Code, string Label)[] DeleteOldUnits => OldRecordings.Units.Select(u => (u, Strings.Get("Unit." + u))).ToArray();
    public static (string Code, string Label)[] SpeechLanguages => Settings.SpeechLanguages.Select(l => (l.Code, Strings.Language == "de" ? l.De : l.En)).ToArray();
    public static (string Code, string Label)[] SpeechModels => new[] { ("auto", Strings.Get("ModelAuto")) }.Concat(WhisperModels.All.Select(m => (m.Id, Strings.Get("Model." + m.Id)))).ToArray();
    public static (string Code, string Label)[] Devices => [("auto", Strings.Get("DeviceAuto")), ("gpu", Strings.Get("DeviceGpu")), ("cpu", Strings.Get("DeviceCpu"))];

    public static (string Code, string Label)[] SampleRates => RecordingFormat.SampleRates.Select(r => (r.ToString(), (r / 1000.0).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo(Strings.Language == "de" ? "de" : "en")) + " kHz")).ToArray();
    public static (string Code, string Label)[] BitRates => RecordingFormat.BitRates.Select(b => (b.ToString(), b / 1000 + " kbps")).ToArray();
    /// <summary>The levels of the sound quality, and "Custom" while the two values below match none of them.</summary>
    public static (string Code, string Label)[] SoundLevels(string level) =>
        RecordingFormat.Levels.Select(l => l.Id).Concat(level == RecordingFormat.Custom ? [RecordingFormat.Custom] : Array.Empty<string>()).Select(id => (id, Strings.Get("Quality." + id))).ToArray();
    public static string SizeNote(int bitRate) => Strings.Get("QualityDetail", RecordingFormat.MegabytesPerHour(bitRate));

    IReadOnlyList<Microphone> connected = [];

    /// <summary>What the microphone list shows until <see cref="LoadMicrophonesAsync"/> is done: the default one and the chosen one, without asking the system.</summary>
    public (string Code, string Label)[] SavedMicrophones =>
        Result.Microphone.Length == 0 ? [("", Strings.Get("MicrophoneDefaultOnly"))] : [("", Strings.Get("MicrophoneDefaultOnly")), (Result.Microphone, Result.MicrophoneName)];

    /// <summary>
    /// The default microphone, all that are connected, and the chosen one also while it is not. Asks in the background: sound
    /// drivers can take seconds to answer, and the dialog must not wait for them.
    /// </summary>
    public async Task<(string Code, string Label)[]> LoadMicrophonesAsync(IAudioRecorder recorder)
    {
        string? standard = null;
        try { (standard, connected) = await Task.Run(recorder.Microphones); }
        catch (Exception ex) { Log.Error("Listing the microphones failed", ex); return SavedMicrophones; }
        var items = new List<(string, string)> { ("", standard == null ? Strings.Get("MicrophoneNone") : Strings.Get("MicrophoneDefault", standard)) };
        items.AddRange(connected.Select(m => (m.Id, m.Name)));
        if (Result.Microphone.Length > 0 && connected.All(m => m.Id != Result.Microphone)) items.Add((Result.Microphone, Strings.Get("MicrophoneGone", Result.MicrophoneName)));
        return items.ToArray();
    }

    // ---- The controls as the dialog opens ----

    public bool CloseToTray => Result.CloseAction != "exit";
    public bool TrayActive => Result.CloseAction == "background";
    /// <summary>A build for development only reports updates and never installs them.</summary>
    public bool AutoUpdate => Result.AutoUpdate && !VersionInfo.IsDebug;
    public string BackupFolderText => Result.BackupFolder.Length > 0 ? Result.BackupFolder : Strings.Get("BackupDefaultFolder");

    /// <summary>The period as typed, brought into 1 day to 3 years; null for anything that is not a number from 1 up.</summary>
    public static int? DeleteOldPeriod(string typed, string unit) =>
        int.TryParse(typed.Trim(), out var n) && n >= 1 ? OldRecordings.Clamp(n, unit) : null;

    /// <summary>The red line under the period: what happens to old recordings with the options as they are right now.</summary>
    public string DeleteOldNote => Strings.Get(Result.Drive.Usable ? "DeleteOldNoteDrive" : "DeleteOldNote");

    public static SettingsEnabled Enabled(bool closeToTray, bool trayActive, bool checkForUpdates, bool backup, bool prune) => new(
        TrayOptions: closeToTray,
        CloseWhileBusy: closeToTray && !trayActive,   // only asked when the tray is inactive
        UpdateOptions: checkForUpdates,
        AutoUpdate: checkForUpdates && !VersionInfo.IsDebug,
        BackupOptions: backup,
        PruneOptions: prune);

    /// <summary>The line under the speech model: the graphics card that was found and the model "Automatic" takes for it.</summary>
    public static string HardwareNote(GpuInfo? gpu)
    {
        var model = Strings.Get("Model." + WhisperModels.Recommend(gpu?.Name, gpu?.VramMb));
        return gpu == null ? Strings.Get("HwUnknown", model) : Strings.Get("HwDetected", gpu.Name, (gpu.VramMb / 1024.0).ToString("0.#"), model);
    }

    /// <summary>
    /// A long path shortened in the middle ("C:\…\Documents\Jotter") so that its end stays readable in the folder field: the
    /// start and the last two folders, or only the last one when those are too long.
    /// </summary>
    public static string ShortPath(string path)
    {
        if (path.Length <= 32) return path;
        var slash = path.Contains('\\') ? '\\' : '/';
        var parts = path.TrimEnd(slash).Split(slash);
        if (parts.Length <= 3) return path;
        var tail = string.Join(slash, parts[^2..]);
        return tail.Length > 26 ? "…" + slash + parts[^1] : parts[0] + slash + "…" + slash + tail;
    }

    /// <summary>What "Check now" found, as the line under the button says it.</summary>
    /// <returns>The text, whether it is an error (shown in red), and the newer version to offer (null: none).</returns>
    public static (string Text, bool Failed, UpdateInfo? Update) UpdateStatus(UpdateResult found) =>
        found.Error != null ? (Strings.Get("UpdateCheckFailed", found.Error), true, null)
        : found.Update == null ? (Strings.Get("UpdateUpToDate"), false, null)
        : (Strings.Get("UpdateAvailable", found.Update.Version), false, found.Update);

    /// <summary>OK was pressed: writes the controls into <see cref="Result"/>.</summary>
    public void Apply(SettingsChoices c)
    {
        Result.UiLanguage = c.UiLanguage;
        Result.SpeechLanguage = c.SpeechLanguage;
        Result.WhisperModel = c.WhisperModel;
        Result.WhisperDevice = c.WhisperDevice;
        Result.RetranscribeStronger = c.RetranscribeStronger;
        Result.Theme = c.Theme;
        Result.Colors = c.Colors;
        Result.Look = c.Look;
        Result.UseLlm = c.UseLlm;
        Result.CloseAction = !c.CloseToTray ? "exit" : c.TrayActive ? "background" : "tray";
        Result.BackupOriginals = c.BackupOriginals;
        Result.OriginalsInDrive = c.OriginalsInDrive;
        var period = int.TryParse(c.BackupPruneValue.Trim(), out var n) && n >= 1 ? n : (int?)null;
        Result.BackupPrune = c.BackupPrune && period != null;   // an invalid number never enables deleting
        if (period is { } valid) Result.BackupPruneValue = valid;
        Result.BackupPruneUnit = c.BackupPruneUnit;
        var old = DeleteOldPeriod(c.DeleteOldValue, c.DeleteOldUnit);
        Result.DeleteOld = c.DeleteOld && old != null;   // an invalid number never enables deleting
        if (old is { } oldValue) { Result.DeleteOldValue = oldValue; Result.DeleteOldUnit = c.DeleteOldUnit; }
        Result.StartInTray = c.StartInTray;
        Result.CloseWhileBusy = c.CloseWhileBusy;
        Result.ConfirmDelete = c.ConfirmDelete;
        Result.NormalizeAudio = c.NormalizeAudio;
        Result.TrimSilence = c.TrimSilence;
        Result.DeclickAudio = c.DeclickAudio;
        Result.DenoiseAudio = c.DenoiseAudio;
        Result.SkipSilence = c.SkipSilence;
        Result.MicrophoneName = c.Microphone.Length == 0 ? "" : connected.FirstOrDefault(m => m.Id == c.Microphone)?.Name ?? Result.MicrophoneName;
        Result.Microphone = c.Microphone;
        Result.RecordSampleRate = c.RecordSampleRate; Result.RecordBitRate = c.RecordBitRate;
        Result.CheckModelUpdates = c.CheckModelUpdates;
        Result.CheckForUpdates = c.CheckForUpdates;
        Result.UpdateChannel = c.UpdateChannel;
        Result.AutoUpdate = c.AutoUpdate && !VersionInfo.IsDebug;
        Result.UpdatePopup = c.UpdatePopup;
    }
}

/// <summary>
/// The "online services" page of the settings without its controls: which provider does what, the access data of each provider
/// and the two things that can refuse OK (a missing key, no consent to send data). Works on a copy.
/// </summary>
public sealed class ApiForm(ApiSettings current)
{
    readonly ApiSettings original = current;
    public ApiSettings Result { get; } = current.Clone();

    /// <summary>Shown in the key field while a key is stored; leaving it unchanged keeps the stored key. The real key is never shown.</summary>
    public const string KeyPlaceholder = "******";

    public static (string Code, string Label)[] FallbackModes => [("ask", Strings.Get("FallbackAsk")), ("always", Strings.Get("FallbackAlways")), ("never", Strings.Get("FallbackNever"))];

    /// <summary>"Transcription + Titles" for the list of providers.</summary>
    public static string Abilities(ProviderInfo info) =>
        (info.Transcribes ? Strings.Get("AbilityTranscribe") : "") + (info.Transcribes && info.Texts ? " + " : "") + (info.Texts ? Strings.Get("AbilityText") : "");

    /// <summary>The page to open first: the provider of the task that is switched on.</summary>
    public string FirstShown(string transcribeProvider, string textProvider) => Result.TextEnabled && !Result.TranscribeEnabled ? textProvider : transcribeProvider;

    public bool HasKey(string providerId) => Result.For(providerId).KeyProtected.Length > 0;
    public string KeyFieldAtStart(string providerId) => HasKey(providerId) ? KeyPlaceholder : "";
    /// <summary>Something else than the placeholder was typed into the key field.</summary>
    public static bool IsNewKey(string typed) => typed.Length > 0 && typed != KeyPlaceholder;
    /// <summary>The line under the key field: a key is stored, none is, or the typed one is saved with OK.</summary>
    public string KeyState(string providerId, string typed) => Strings.Get(IsNewKey(typed) ? "ApiKeyPending" : HasKey(providerId) ? "ApiKeySaved" : "ApiKeyNone");
    public void RemoveKey(string providerId) => Result.For(providerId).KeyProtected = "";
    /// <summary>The key a request to the provider uses right now: the typed one, else the stored one.</summary>
    public string KeyFor(string providerId, string typed) => IsNewKey(typed) ? typed : Result.For(providerId).Key;

    /// <summary>The fields of one provider as the user left them; a model is null where the provider has no such task.</summary>
    public sealed record Access(ProviderInfo Info, string Endpoint, string? TranscribeModel, string? TextModel, string Key);

    /// <summary>
    /// Writes the page into <see cref="Result"/>. Returns the provider that was chosen for a task but has no key (the dialog then
    /// stays open and shows its access data); null when nothing is missing.
    /// </summary>
    /// <param name="longOnly">"Use Cloud for long recordings only": stored as it is, also while <paramref name="transcribe"/> is off.</param>
    public string? Apply(bool transcribe, string transcribeProvider, bool text, string textProvider, IEnumerable<Access> providers, bool longOnly = false)
    {
        Result.TranscribeEnabled = transcribe;
        Result.LongOnly = longOnly;
        Result.TranscribeProvider = transcribeProvider;
        Result.TextEnabled = text;
        Result.TextProvider = textProvider;

        foreach (var p in providers)
        {
            var c = Result.For(p.Info.Id);
            // Values equal to the default are stored as "" so that later default updates apply.
            c.Endpoint = p.Endpoint.Trim() == p.Info.DefaultUrl ? "" : p.Endpoint.Trim();
            if (p.TranscribeModel != null) c.TranscribeModel = p.TranscribeModel.Trim() == p.Info.TranscribeModel ? "" : p.TranscribeModel.Trim();
            if (p.TextModel != null) c.TextModel = p.TextModel.Trim() == p.Info.TextModel ? "" : p.TextModel.Trim();
            if (IsNewKey(p.Key)) c.Key = p.Key;   // placeholder or blank = keep the saved key
        }

        // A selected provider needs a key (except a custom/local server, which may not use one).
        foreach (var (on, id) in new[] { (Result.TranscribeEnabled, Result.TranscribeProvider), (Result.TextEnabled, Result.TextProvider) })
            if (on && id != "custom" && !HasKey(id)) return id;
        return null;
    }

    /// <summary>
    /// Why the switch "Local AI for titles and corrections" is greyed out while <paramref name="provider"/> does both. Its value stays
    /// and goes on deciding whether the local AI stands in when the service fails.
    /// </summary>
    public static string LocalAiNote(string provider, bool localAi, string fallbackMode) =>
        Strings.Get(localAi && fallbackMode != "never" ? "LocalAiStandsIn" : "LocalAiNotUsed", ApiProviders.Get(provider).Name);

    /// <summary>After <see cref="Apply"/>: sending data to a provider needs an explicit yes whenever an online service gets switched on or its provider changes.</summary>
    public bool NeedsConsent =>
        (Result.TranscribeEnabled && (!original.TranscribeEnabled || original.TranscribeProvider != Result.TranscribeProvider))
        || (Result.TextEnabled && (!original.TextEnabled || original.TextProvider != Result.TextProvider));
}

/// <summary>
/// The Google Drive dialog without its window: sign-in and sign-out, an own Google Cloud client, and what OK checks. Works on
/// a copy; Jotter uses its own folder "Jotter" in My Drive.
/// </summary>
/// <param name="openBrowser">Opens the Google sign-in page in the user's browser.</param>
public sealed class DriveForm(DriveSettings current, string audioFolder, Action<string> openBrowser)
{
    readonly DriveSettings original = current;
    public DriveSettings Result { get; } = current.Clone();
    bool signedInHere;
    string clientIdTyped = current.ClientId, secretTyped = "";

    /// <summary>Shown in the secret field while one is stored; the stored secret is never shown.</summary>
    public const string SecretPlaceholder = "******";
    public const string HelpUrl = "https://github.com/Zytrel/Jotter#google-drive-optional";

    public string SecretFieldAtStart => Result.ClientSecretProtected.Length > 0 ? SecretPlaceholder : "";
    /// <summary>The fields for an own client are open from the start when one is needed or in use.</summary>
    public bool AdvancedOpen => !GoogleClientConfig.HasDefault || Result.ClientId.Length > 0;

    /// <summary>The stored sign-in no longer works: shown in red until the user signs in again.</summary>
    public bool Expired => !Result.SignedIn && Result.ReauthNeeded;
    public string StateText => Expired ? Strings.Get("DriveExpired")
        : Result.SignedIn ? Strings.Get("DriveSignedIn", Result.AccountHint.Length > 0 ? Result.AccountHint : "Google")
        : Strings.Get("DriveNotSignedIn");
    public string SignInText => Strings.Get(Result.SignedIn ? "DriveSignInAgain" : "DriveSignIn");

    /// <summary>The times the two lists offer, each with its text, and which one is chosen.</summary>
    public IReadOnlyList<(int Minutes, string Text)> PollOpenChoices { get; } = DriveSettings.PollOpenChoices.Select(m => (m, PollText(m, "DrivePollManual"))).ToList();
    public IReadOnlyList<(int Minutes, string Text)> PollTrayChoices { get; } = DriveSettings.PollTrayChoices.Select(m => (m, PollText(m, "DrivePollOff"))).ToList();
    public int PollOpen { get => DriveSettings.PollMinutes(Result.PollOpenMinutes, DriveSettings.PollOpenChoices); set => Result.PollOpenMinutes = DriveSettings.PollMinutes(value, DriveSettings.PollOpenChoices); }
    public int PollTray { get => DriveSettings.PollMinutes(Result.PollTrayMinutes, DriveSettings.PollTrayChoices); set => Result.PollTrayMinutes = DriveSettings.PollMinutes(value, DriveSettings.PollTrayChoices); }

    /// <summary>"Save transcripts as Google Docs"; a change counts as the newest for all devices.</summary>
    public bool Docs
    {
        get => Result.Docs;
        set
        {
            var changed = value != original.Docs;
            (Result.Docs, Result.DocsAt) = (value, changed ? Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), original.DocsAt + 1) : original.DocsAt);
            // Only in the folder it was meant for: after signing out or in with another account nothing is deleted.
            Result.DocsTrash = !value && (changed ? TrashDocs : original.DocsTrash) && Result.FolderId == original.FolderId;
        }
    }

    /// <summary>The answer to the question when "Save transcripts as Google Docs" is switched off: delete the docs. Set it before <see cref="Docs"/>.</summary>
    public bool TrashDocs { get; set; }

    /// <summary>Is there anything to ask when the option is switched off? Only if it was on when the dialog opened and Jotter can still reach its docs.</summary>
    public bool AsksAboutDocs(bool enabled) => original.Docs && enabled && Result.SignedIn && Result.FolderId.Length > 0 && Result.FolderId == original.FolderId;

    static string PollText(int minutes, string never) => minutes == 0 ? Strings.Get(never) : minutes == 60 ? Strings.Get("DrivePollHour") : Strings.Get("DrivePollMinutes", minutes);

    static bool IsNewSecret(string typed) => typed.Length > 0 && typed != SecretPlaceholder;
    /// <summary>Typed secret, else the stored one, else the built-in client's.</summary>
    string SecretOf(string typed) => typed == SecretPlaceholder ? Result.EffectiveClientSecret : typed.Length > 0 ? typed : GoogleClientConfig.Default.Secret;
    static string ClientIdOf(string typed) => typed.Trim().Length > 0 ? typed.Trim() : GoogleClientConfig.Default.Id;
    GoogleAuth Auth() => new(ClientIdOf(clientIdTyped), SecretOf(secretTyped), Result.RefreshToken);

    /// <summary>
    /// Signs in with Google in the browser, reads the account and finds (or creates) the Drive folder.
    /// Returns what went wrong, for the user; null when it worked or was cancelled (<see cref="Result"/> says which).
    /// </summary>
    public async Task<string?> SignInAsync(string clientId, string secret, CancellationToken ct)
    {
        (clientIdTyped, secretTyped) = (clientId, secret);
        if (ClientIdOf(clientId).Length == 0 || SecretOf(secret).Length == 0) return Strings.Get("DriveNeedClient");
        var auth = new GoogleAuth(ClientIdOf(clientId), SecretOf(secret));
        try
        {
            var token = await auth.SignInAsync(openBrowser, ct);
            Result.ClientId = clientId.Trim();
            if (IsNewSecret(secret)) Result.ClientSecret = secret;
            Result.RefreshToken = token;
            Result.MarkSignedIn(ClientIdOf(clientId));
            signedInHere = true;
            var drive = new DriveClient(auth);
            try { Result.AccountHint = await drive.AccountEmailAsync(); } catch (Exception ex) { Log.Info("Reading the Drive account failed: " + ex.Message); }
            await ResolveFolderAsync(drive, ct);
            Log.Info("Signed in to Google Drive");
            return null;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { Log.Error("Google sign-in failed", ex); return ex.Message; }
    }

    public async Task SignOutAsync(string clientId, string secret)
    {
        (clientIdTyped, secretTyped) = (clientId, secret);
        try { await Auth().SignOutAsync(); } catch (Exception ex) { Log.Info("Sign-out: " + ex.Message); }
        Result.RefreshTokenProtected = ""; Result.AccountHint = ""; Result.FolderId = ""; Result.FolderPath = ""; Result.TokenClientId = ""; Result.ReauthNeeded = false;
        Log.Info("Signed out of Google Drive");
    }

    /// <summary>Id and secret from the JSON file that Google Cloud offers as download for a client; an error text when it is not such a file.</summary>
    public static (string Id, string Secret, string? Error) ReadClientFile(string json)
    {
        var (id, secret) = GoogleClientConfig.Parse(json);
        return id.Length == 0 || secret.Length == 0 ? ("", "", Strings.Get("DriveBadJson")) : (id, secret, null);
    }

    /// <summary>Finds (or creates) the folder "Jotter" in My Drive and remembers it.</summary>
    async Task ResolveFolderAsync(DriveClient drive, CancellationToken ct)
    {
        var folder = await drive.FindOrCreateRootFolderAsync(DriveSettings.FolderName, ct);
        Result.FolderId = folder.Id; Result.FolderPath = Strings.Get("DriveMyDrive") + " / " + folder.Name;
    }

    /// <summary>
    /// OK was pressed: writes the fields into <see cref="Result"/> and checks them. Returns what is missing (the dialog stays
    /// open); null when it can go on with <see cref="FinishAsync"/>.
    /// </summary>
    /// <param name="mirrorWarning">Drive gets switched on for an audio folder that already lies inside a Google Drive folder of this PC: warn once.</param>
    public string? Accept(string clientId, string secret, bool enabled, out bool mirrorWarning)
    {
        (clientIdTyped, secretTyped) = (clientId, secret);
        mirrorWarning = false;
        var id = clientId.Trim();
        // A sign-in belongs to the client it was made with: a changed id invalidates it.
        if (!signedInHere && id != original.ClientId) Result.RefreshTokenProtected = "";
        Result.ClientId = id;
        if (IsNewSecret(secret)) Result.ClientSecret = secret;
        else if (secret.Length == 0) Result.ClientSecretProtected = "";   // emptied: use the built-in client again
        Result.Enabled = enabled;
        if (Result.Enabled && !Result.SignedIn) return Strings.Get("DriveIncomplete");
        if (Result.Enabled && !AudioFolder.IsUsable(audioFolder)) return Strings.Get("DriveNeedFolder");
        mirrorWarning = Result.Enabled && !original.Enabled && DriveMirror.IsInside(audioFolder);
        return null;
    }

    /// <summary>After <see cref="Accept"/>: a sign-in without a folder yet gets its folder. Returns what went wrong; null when the dialog can close.</summary>
    public async Task<string?> FinishAsync()
    {
        if (!Result.SignedIn || Result.FolderId.Length > 0) return null;
        try { await ResolveFolderAsync(new DriveClient(Auth()), CancellationToken.None); return null; }
        catch (Exception ex) { Log.Error("Choosing the Drive folder failed", ex); return ex.Message; }
    }
}
