using Jotter.Core;
using Jotter.Local;

namespace Jotter.Desktop;

/// <summary>Buttons of a question, as the user sees them.</summary>
public enum Ask { Ok, OkCancel, YesNo, YesNoCancel }

/// <summary>The button the user chose. Closing a question without choosing: Ok for <see cref="Ask.Ok"/>, No for <see cref="Ask.YesNo"/>, else Cancel.</summary>
public enum Answer { Ok, Cancel, Yes, No }

public enum UpdateChoice { Later, OpenPage, Install }

/// <summary>The line under the notes: folder, Google Drive, note count and processing status.</summary>
/// <param name="Folder">The audio folder; null when none is chosen.</param>
public sealed record HeaderState(string? Folder, string FolderTip, bool DriveShown, bool DriveFailed, string DriveTip, string RefreshTip,
    int Count, string CountTip, string Status);

/// <summary>
/// One of the three status lights. Working = this backend does work right now (gold, pulsing), Ready = it can be used,
/// Failed = something failed on it in the last run (red x), Off = switched off for the speech model in the settings.
/// </summary>
public sealed record LightView(bool Working, bool Ready, bool Failed, bool Off, string Tip);

/// <summary>One part of the line about the open recording ("Normalized", "Trim silence"). Without <see cref="Click"/> it is plain text.</summary>
public sealed record AudioActionItem(string Text, Action? Click);

/// <summary>What the settings sheet needs from the running app.</summary>
/// <param name="ModelUse">The local models the current settings use, and whether a run is going on right now.</param>
/// <param name="Update">A newer version that was found already.</param>
/// <param name="CheckNow">"Check now" for the given release channel.</param>
/// <param name="DriveSaved">The Google Drive dialog was confirmed: its settings are stored at once.</param>
/// <param name="OpenDrive">Go straight to the Google Drive dialog.</param>
/// <param name="OpenOnline">Go straight to the page of the online services.</param>
public sealed record SettingsRequest(Settings Current, string ModelsDir, Func<(ISet<string> Used, bool Busy)> ModelUse, UpdateInfo? Update,
    Func<string, Task<UpdateResult>> CheckNow, Action<DriveSettings> DriveSaved, bool OpenDrive, bool OpenOnline = false)
{
    /// <summary>Measures the speech models.</summary>
    public required RunBenchmark Benchmark { get; init; }
}

/// <summary>Runs the benchmark of the speech models. False: not now, because recordings are being processed.</summary>
/// <param name="report">Called on the UI thread with every step.</param>
public delegate Task<bool> RunBenchmark(IReadOnlyList<WhisperModelInfo> models, IReadOnlyList<WhisperDevice> devices,
    Action<WhisperModelInfo, WhisperDevice, BenchmarkResult> report, CancellationToken ct);

/// <summary>
/// The main window as <see cref="MainPresenter"/> sees it: it shows what it is told and has no rules of its own. All members are
/// used on the UI thread only. Questions return a task so that a UI without blocking dialogs can implement them; a window that
/// blocks returns a finished task.
/// </summary>
public interface IMainView
{
    // ---- The window ----

    /// <summary>The window is shown (maybe minimized), not hidden in the tray.</summary>
    bool IsVisible { get; }
    /// <summary>A dialog of the window is open.</summary>
    bool HasOpenDialog { get; }
    /// <summary>Shows the window and brings it back from minimized; with <paramref name="activate"/> also to the front.</summary>
    void ShowWindow(bool activate);
    void HideWindow();
    /// <summary>Closes the window; it asks <see cref="MainPresenter.ClosingAsync"/> first.</summary>
    void CloseWindow();
    void ShutdownApp();
    /// <summary>Sets all static texts in the current language (<see cref="Strings.Language"/>).</summary>
    void ApplyLanguage();
    /// <summary>The theme (<see cref="AppTheme"/>) with the colors of "Custom", and the look ("classic" or "modern").</summary>
    void ApplyTheme(string theme, string look, AppColors? colors = null);

    // ---- Header ----

    void ShowHeader(HeaderState header);
    void ShowLights(LightView cpu, LightView gpu, LightView cloud);
    void ShowAutoTranscribe(bool on);
    /// <summary>The cloud pulses while a sync runs; it ends softly unless the sync failed.</summary>
    void ShowDriveSyncing(bool syncing, bool failed);

    // ---- The progress strip ----

    /// <summary>Opens the strip for new work: no text yet, an endless bar, and the hint below when given.</summary>
    void StripOpen(string? hint);
    /// <param name="percent">Below 0: not known.</param>
    void StripProgress(string text, int percent, bool cancellable);
    /// <summary>"Cancel" was taken: the button is off until the work has stopped.</summary>
    void StripCancelling(string text);
    /// <summary>The work ended. With a <paramref name="problem"/> it stays visible in red with a link to the log (and "Retry"); without, the strip closes.</summary>
    void StripDone(string? problem, bool retry);
    void StripClose();
    void StripRetryTaken();

    // ---- The list ----

    string? SelectedNote { get; set; }
    /// <summary>Shows these notes (grouped by day). The selected note may stay selected when it is among them; otherwise the selection is cleared.</summary>
    void SetNotes(List<string> names);
    /// <summary>Draws the entries again (marks, lengths, language); the selection stays.</summary>
    void RefreshRows();
    string SearchText { get; }
    bool UnreadOnly { get; }
    bool StarredOnly { get; }
    /// <summary>Only recordings of <see cref="CloudUse.Long"/> or more (the look "Modern" has this filter).</summary>
    bool LongOnly { get; }
    /// <summary><paramref name="nothingFound"/>: the search or a filter leaves no note. <paramref name="reading"/>: none yet, the lengths the filter asks for are still being read.</summary>
    void ShowListHeader(int unread, bool nothingFound, bool reading);
    /// <summary>A line over the lower end of the list, with a button for <see cref="MainPresenter.UndoDelete"/> when <paramref name="undo"/> is set; null takes it away.</summary>
    void ShowBar(string? text, bool undo);

    // ---- The open note ----

    /// <summary>False: the "no note selected" page.</summary>
    bool NoteOpen { set; }
    string TitleText { get; set; }
    bool TitleReadOnly { get; set; }
    /// <summary>"Save changes" behind the title: there only while the title box holds an edit that was not saved.</summary>
    bool TitleSaveVisible { set; }
    string TranscriptText { get; set; }
    bool TranscriptReadOnly { set; }
    /// <summary>
    /// The transcript in the making, shown in place of the transcript box, for reading only; null brings the box back. It is never
    /// part of <see cref="TranscriptText"/>. Usually called with the same text and more behind it: the place being read must stay.
    /// </summary>
    void ShowDraft(string? text);
    /// <summary>How far the text in the making is scrolled down.</summary>
    double DraftOffset { get; }
    void ScrollTranscriptTo(double offset);
    /// <summary>"Save changes" below the transcript: there only while the transcript holds an edit that was not saved.</summary>
    bool TranscriptSaveVisible { set; }
    /// <summary>The cursor is in the title or the transcript.</summary>
    bool EditingText { get; }
    void FocusTranscript();
    void FocusTitle();
    string MetaText { set; }
    bool CanPlay { set; }
    /// <summary>The ±5 s buttons and the speed button.</summary>
    bool CanSkip { set; }
    bool CanRetranscribe { set; }
    bool CanDelete { set; }
    bool CanInfo { set; }
    /// <summary>The loudness outline of the recording; null while it is not measured.</summary>
    float[]? WavePeaks { get; set; }
    /// <summary>Where nobody speaks for a while, as parts of the length (0 to 1): a band behind the waveform.</summary>
    IReadOnlyList<(double Start, double End)> WavePauses { set; }
    /// <summary>The bars move like a wave while the recording is edited.</summary>
    bool WaveWorking { set; }
    void ShowAudioActions(IReadOnlyList<AudioActionItem> items, bool canRestore);
    /// <summary>The recording is still being measured: nothing is shown, but the room for the line is kept, so that nothing moves when it comes.</summary>
    void ExpectAudioActions();
    void HideAudioActions();
    bool AudioActionsEnabled { set; }

    // ---- Playback ----

    void ShowPlaying(bool playing);
    void ShowSeek(TimeSpan position, TimeSpan total);
    void ShowSpeed(double speed);
    /// <summary>Marks the passage of the transcript that is heard right now and keeps it in view; null marks nothing.</summary>
    void ShowHeard(TextPassage? passage);

    // ---- Recording ----

    /// <summary>Whether a microphone is connected; without one there is no record button. Never touches the page of a running recording.</summary>
    void ShowMicrophone(bool connected);
    /// <summary>The page of a running recording takes the place of the open note, and the list steps back; null brings both back.</summary>
    void ShowRecording(RecordingView? recording);
    /// <summary>Ten times a second while a recording runs.</summary>
    /// <param name="levels">The loudest moment of each tenth of a second, 0 to 1, newest last.</param>
    void ShowRecordingLevel(string time, float[] levels, int levelCount, string storageLeft);

    // ---- Questions and dialogs ----

    /// <param name="owned">False: the question does not belong to the window (it may be hidden in the tray).</param>
    Task<Answer> AskAsync(string text, Ask buttons = Ask.Ok, string title = "Jotter", bool owned = true);
    /// <summary>Explains that the Google account behind the Gemini key has no credit left, and how to get to the free tier.</summary>
    /// <param name="question">Whether the local model may stand in (true = yes); null when there is nothing to ask.</param>
    Task<bool> ShowGeminiCreditAsync(string? question);
    /// <summary>The question before edits are lost ("Discard" / "Keep editing"): true = discard them.</summary>
    Task<bool> ConfirmDiscardAsync(string question);
    /// <summary>A question with "Don't ask again" (left out when <paramref name="remember"/> is false). Yes = the first button.</summary>
    Task<(bool Yes, bool DontAskAgain)> ConfirmAsync(string title, string text, string yes, string no, bool remember = true);
    Task<(UpdateChoice Choice, bool DontShowAgain)> OfferUpdateAsync(UpdateInfo update, bool canInstall, string? note);
    Task ShowNoteInfoAsync(IReadOnlyList<(string Label, string Value)> rows);
    /// <summary>The settings; null when they were cancelled.</summary>
    Task<Settings?> EditSettingsAsync(SettingsRequest request);
    Task<string?> PickFolderAsync(string? startIn);
    /// <summary>Audio files to add; empty when that was cancelled.</summary>
    Task<IReadOnlyList<string>> PickAudioAsync();
    /// <summary>The page of the first start; null when it was closed without "Get started".</summary>
    /// <param name="folder">The audio folder it offers.</param>
    Task<WelcomeChoice?> WelcomeAsync(string folder);
}
