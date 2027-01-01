using System.Collections.Concurrent;
using Jotter.Core;
using Jotter.Desktop;
using Jotter.Local;

namespace Jotter.Tests;

/// <summary>
/// A UI thread for tests: what is posted runs one after the other on the thread that called <see cref="Run"/>, like a
/// dispatcher does. Awaits inside the test body come back to that thread too.
/// </summary>
sealed class TestUi : SynchronizationContext, IUiThread
{
    readonly BlockingCollection<Action> queue = new();
    Thread? loop;
    public readonly List<TestTimer> Timers = new();

    public override void Post(SendOrPostCallback d, object? state) => queue.Add(() => d(state));
    public override void Send(SendOrPostCallback d, object? state) => Invoke(() => d(state));
    public void Post(Action action) => queue.Add(action);

    public void Invoke(Action action)
    {
        if (Thread.CurrentThread == loop) { action(); return; }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        queue.Add(() => { try { action(); } catch (Exception ex) { error = ex; } finally { done.Set(); } });
        if (!done.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("The test's UI thread does not run any more.");
        if (error != null) throw new InvalidOperationException("Failed on the UI thread", error);
    }

    public T Invoke<T>(Func<T> function) { T result = default!; Invoke(() => { result = function(); }); return result; }

    public IUiTimer CreateTimer(TimeSpan interval) { var t = new TestTimer(interval); Timers.Add(t); return t; }

    /// <summary>The one timer with this interval.</summary>
    public TestTimer Timer(TimeSpan interval) => Timers.Single(t => t.Interval == interval);

    /// <summary>Runs the test body on this thread and everything that is posted meanwhile, until the body has ended.</summary>
    public void Run(Func<Task> body)
    {
        var before = Current;
        loop = Thread.CurrentThread;
        SetSynchronizationContext(this);
        try
        {
            var task = body();
            while (!task.IsCompleted) if (queue.TryTake(out var next, 20)) next();
            task.GetAwaiter().GetResult();
        }
        finally { SetSynchronizationContext(before); }
    }

    /// <summary>Waits, with the UI thread running, until something that happens in the background has happened.</summary>
    public static async Task Until(Func<bool> done, string what)
    {
        var happened = false;
        for (var i = 0; i < 1000 && !(happened = Done()); i++) await Task.Delay(10);
        Assert.True(happened || done(), "Did not happen: " + what);

        // Windows lets nobody read a file in the moment in which the app replaces it: not yet, then.
        bool Done()
        {
            try { return done(); }
            catch (IOException) { return false; }
        }
    }
}

sealed class TestTimer(TimeSpan interval) : IUiTimer
{
    public TimeSpan Interval => interval;
    public event EventHandler? Tick;
    public bool IsEnabled { get; private set; }
    public void Start() => IsEnabled = true;
    public void Stop() => IsEnabled = false;
    public void Fire() => Tick?.Invoke(this, EventArgs.Empty);
}

/// <summary>A window without a screen: it keeps what it was told to show and answers questions as the test says.</summary>
sealed class FakeView : IMainView
{
    public MainPresenter Presenter = null!;

    // ---- The window ----
    public bool IsVisible { get; set; } = true;
    public bool HasOpenDialog { get; set; }
    public bool Closed, ShutDown;
    public string Theme = "", Look = "";
    public void ShowWindow(bool activate) => IsVisible = true;
    public void HideWindow() => IsVisible = false;
    public void CloseWindow() => Closed = true;
    public void ShutdownApp() => ShutDown = true;
    public void ApplyLanguage() { }
    public AppColors? Colors;
    public void ApplyTheme(string theme, string look, AppColors? colors = null) => (Theme, Look, Colors) = (theme, look, colors);

    // ---- Header ----
    public HeaderState Header = null!;
    public (LightView Cpu, LightView Gpu, LightView Cloud) Lights;
    public bool AutoTranscribe;
    public void ShowHeader(HeaderState header) => Header = header;
    public void ShowLights(LightView cpu, LightView gpu, LightView cloud) => Lights = (cpu, gpu, cloud);
    public void ShowAutoTranscribe(bool on) => AutoTranscribe = on;
    /// <summary>How many syncs with Drive began, and whether one is on the way.</summary>
    public int DriveSyncs;
    public bool DriveBusy;
    public void ShowDriveSyncing(bool syncing, bool failed) { if (syncing) DriveSyncs++; DriveBusy = syncing; }

    // ---- The progress strip ----
    /// <summary>What the strip was told, in order: "open", "progress", "cancelling", "done", "problem: …", "close".</summary>
    public readonly List<string> Strip = new();
    public bool StripCancellable, StripRetry;
    public string StripText = "";
    public void StripOpen(string? hint) => Strip.Add("open");
    public void StripProgress(string text, int percent, bool cancellable) { if (Strip.LastOrDefault() != "progress") Strip.Add("progress"); StripText = text; StripCancellable = cancellable; }
    public void StripCancelling(string text) { Strip.Add("cancelling"); StripText = text; }
    public void StripDone(string? problem, bool retry) { Strip.Add(problem == null ? "done" : "problem: " + problem); StripRetry = retry; }
    public void StripClose() => Strip.Add("close");
    public bool StripIsOpen() => Strip.Count > 0 && Strip[^1] is not ("close" or "done");
    public void StripRetryTaken() => StripRetry = false;

    // ---- The list ----
    string? selected;
    public List<string> Notes = new();
    public int RowsRedrawn;
    public string SearchText { get; set; } = "";
    public bool UnreadOnly { get; set; }
    public bool StarredOnly { get; set; }
    public bool LongOnly { get; set; }
    public int Unread;
    public bool NothingFound, ListReading;

    /// <summary>Like a list box: another selection tells the presenter, the same one does not.</summary>
    public string? SelectedNote
    {
        get => selected;
        set
        {
            if (value != null && !Notes.Contains(value)) value = null;
            if (value == selected) return;
            selected = value;
            Presenter.SelectionChanged();
        }
    }
    /// <summary>The window builds its list anew now and then (another day, many changes), which clears the selection.</summary>
    public bool RebuildsList;
    public void SetNotes(List<string> names) { Notes = names; if (RebuildsList || selected == null || !names.Contains(selected)) SelectedNote = null; }
    public void RefreshRows() => RowsRedrawn++;
    public void ShowListHeader(int unread, bool nothingFound, bool reading) { Unread = unread; NothingFound = nothingFound; ListReading = reading; }

    /// <summary>The line over the list; null when there is none.</summary>
    public string? Bar;
    public bool BarUndo;
    public readonly List<string> Bars = new();
    public void ShowBar(string? text, bool undo) { Bar = text; BarUndo = undo; if (text != null) Bars.Add(text); }

    // ---- The open note ----
    string transcript = "";
    public bool NoteOpen { get; set; }
    string title = "";
    public string TitleText { get => title; set { title = value; Presenter?.TitleChanged(); } }
    public bool TitleSaveVisible { get; set; }
    public bool TranscriptSaveVisible { get; set; }
    public int TitleFocused;
    public void FocusTitle() => TitleFocused++;
    public bool TitleReadOnly { get; set; }
    /// <summary>Like a text box: every change of the text is reported, also the ones the presenter makes.</summary>
    public string TranscriptText { get => transcript; set { transcript = value; Presenter.TranscriptChanged(); } }
    public bool TranscriptReadOnly { get; set; }
    /// <summary>The transcript in the making; null while the transcript box is shown.</summary>
    public string? Draft;
    /// <summary>Everything that was shown as such, in order.</summary>
    public readonly List<string?> Drafts = new();
    public double DraftOffset { get; set; }
    public double? ScrolledTo;
    public void ShowDraft(string? text) { Draft = text; Drafts.Add(text); }
    public void ScrollTranscriptTo(double offset) => ScrolledTo = offset;
    public bool EditingText { get; set; }
    public int TranscriptFocused;
    public void FocusTranscript() => TranscriptFocused++;
    public string MetaText { get; set; } = "";
    public bool CanPlay { get; set; }
    public bool CanSkip { get; set; }
    public bool CanRetranscribe { get; set; }
    public bool CanDelete { get; set; }
    public bool CanInfo { get; set; }
    public float[]? WavePeaks { get; set; }
    public IReadOnlyList<(double Start, double End)> WavePauses { get; set; } = [];
    public bool WaveWorking { get; set; }
    public IReadOnlyList<AudioActionItem>? AudioActions;
    public bool CanRestore;
    public void ShowAudioActions(IReadOnlyList<AudioActionItem> items, bool canRestore) { AudioActions = items; CanRestore = canRestore; AudioExpected = false; }
    public void HideAudioActions() { AudioActions = null; CanRestore = AudioExpected = false; }
    public bool AudioExpected;
    public void ExpectAudioActions() { HideAudioActions(); AudioExpected = true; }
    public bool AudioActionsEnabled { get; set; } = true;

    // ---- Playback ----
    public bool Playing;
    public TimeSpan Position, Total;
    public double Speed = 1;
    public void ShowPlaying(bool playing) => Playing = playing;
    public void ShowSeek(TimeSpan position, TimeSpan total) { Position = position; Total = total; }
    public void ShowSpeed(double speed) => Speed = speed;
    TextPassage? heard;
    /// <summary>The words marked as heard right now.</summary>
    public string? Heard => heard is { } p ? transcript[p.Start..p.End] : null;
    public void ShowHeard(TextPassage? passage) => heard = passage;

    // ---- Recording ----
    public RecordingView? Recording;
    public (string Time, float[] Levels, string Storage) Level;
    public bool RecordButton = true;
    public void ShowMicrophone(bool connected) => RecordButton = connected;
    public void ShowRecording(RecordingView? recording) => Recording = recording;
    public void ShowRecordingLevel(string time, float[] levels, int levelCount, string storageLeft) => Level = (time, levels, storageLeft);

    // ---- Questions and dialogs ----
    public readonly List<string> Asked = new();
    public Func<string, Answer> Answer = _ => Desktop.Answer.Ok;
    public (bool Yes, bool DontAskAgain) Confirm = (true, false);
    public readonly List<string> Confirmed = new();
    public bool Discard;
    public IReadOnlyList<(string Label, string Value)>? Info;
    public Func<SettingsRequest, Settings?> EditSettings = _ => null;
    public string? PickedFolder;

    public Task<Answer> AskAsync(string text, Ask buttons = Ask.Ok, string title = "Jotter", bool owned = true) { Asked.Add(text); return Task.FromResult(Answer(text)); }
    public readonly List<string?> CreditShown = new();
    public bool CreditAnswer;
    public Task<bool> ShowGeminiCreditAsync(string? question) { CreditShown.Add(question); return Task.FromResult(CreditAnswer); }
    public readonly List<string> DiscardAsked = new();
    public Task<bool> ConfirmDiscardAsync(string question) { DiscardAsked.Add(question); return Task.FromResult(Discard); }
    public Task<(bool Yes, bool DontAskAgain)> ConfirmAsync(string title, string text, string yes, string no, bool remember = true) { Confirmed.Add(text); return Task.FromResult(Confirm); }
    public Task<(UpdateChoice Choice, bool DontShowAgain)> OfferUpdateAsync(UpdateInfo update, bool canInstall, string? note) => Task.FromResult((UpdateChoice.Later, false));
    public Task ShowNoteInfoAsync(IReadOnlyList<(string Label, string Value)> rows) { Info = rows; return Task.CompletedTask; }
    public Task<Settings?> EditSettingsAsync(SettingsRequest request) => Task.FromResult(EditSettings(request));
    public Task<string?> PickFolderAsync(string? startIn) => Task.FromResult(PickedFolder);
    public IReadOnlyList<string> PickedAudio = [];
    public Task<IReadOnlyList<string>> PickAudioAsync() => Task.FromResult(PickedAudio);
    /// <summary>The page of the first start; the test answers it with the folder it offers.</summary>
    public Func<string, WelcomeChoice?> Welcome = _ => null;
    public int Welcomed;
    public Task<WelcomeChoice?> WelcomeAsync(string folder) { Welcomed++; return Task.FromResult(Welcome(folder)); }

    /// <summary>The user types in the transcript.</summary>
    public void Type(string text) => TranscriptText = text;
}

/// <summary>A computer without sound, tray or graphics card; the model helper is whatever the test puts there.</summary>
sealed class FakePlatform(string dataDir) : IDesktopPlatform
{
    public readonly FakePlayer Player = new();
    public readonly FakeTray Tray = new();
    public readonly FakeLab Lab = new(dataDir);
    public readonly List<string> Opened = new();
    public int HelperStarts;
    /// <summary>The model helper of the next start; without one, starting it fails the test.</summary>
    public Func<IHostLink>? Helper;

    public IAutostart Autostart { get; } = new NoAutostart();
    public IAudioPlayer AudioPlayer => Player;
    public GpuInfo? Gpu { get; set; }
    public IGpuBackend GpuBackend { get; } = new NoCard();
    public IAudioLab AudioLab => Lab;
    public readonly FakeRecorder Mic = new();
    public IAudioRecorder Recorder => Mic;
    public HostLauncher ModelHelper => _ =>
    {
        HelperStarts++;
        return Helper?.Invoke() ?? throw new InvalidOperationException("This test does not expect a model helper.");
    };
    public IAudioTools CreateAudioTools(bool declick = false, bool denoise = false) { ToolsAsked.Add((declick, denoise)); return new Tools(this); }
    /// <summary>Every recording as the speech model gets it.</summary>
    public byte[] Sound = [1, 2, 3];
    /// <summary>What the audio tools were made for, in order.</summary>
    public readonly List<(bool Declick, bool Denoise)> ToolsAsked = new();
    public ITray CreateTray() => Tray;
    public void OpenFolder(string path) => Opened.Add(path);
    public void OpenUrl(string url) => Opened.Add(url);

    sealed class NoAutostart : IAutostart { public bool IsEnabled() => false; public void Set(bool on) { } }

    sealed class NoCard : IGpuBackend
    {
        public string Name => "none";
        public string? FindProblem() => null;
        public bool IsLoadedRuntime(string loadedLibrary) => false;
        public bool PreferCpu(GpuInfo? gpu) => true;
        public bool HasRoom(long neededMb) => true;
        public void PrepareTextModel() { }
    }

    /// <summary>Called when a recording gets its audio edits, with its path; does the edit.</summary>
    public Action<string>? Normalizing;
    /// <summary>The sound of one recording, where <see cref="Sound"/> is not enough.</summary>
    public Func<string, byte[]?>? SoundOf;

    sealed class Tools(FakePlatform platform) : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) => new MemoryStream(platform.SoundOf?.Invoke(path) ?? platform.Sound);
        public void NormalizeInPlace(string path) => platform.Normalizing?.Invoke(path);
    }
}

sealed class FakeLab(string dataDir) : IAudioLab
{
    public AudioEditHistory History { get; } = new(Path.Combine(dataDir, "edits"));
    public AnalysisStore Store { get; } = new(Path.Combine(dataDir, "analysis"));
    /// <summary>The recordings measured so far, and whether from a copy (<c>aside</c>).</summary>
    public readonly List<(string Name, bool Aside)> Measured = new();
    public AudioAnalysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false, bool aside = false)
    {
        lock (Measured) Measured.Add((Path.GetFileNameWithoutExtension(path), aside));
        return new([0.1f, 0.6f, 0.3f], 1, null) { Pauses = [new(15_000, 30_000)], Skips = [new(15_350, 29_750)] };
    }
    /// <summary>What was measured before the test, by name.</summary>
    public readonly Dictionary<string, AudioAnalysis> Before = new();
    public AudioAnalysis? Known(string path, int slices, bool declick = false, bool findThumps = false) => Before.GetValueOrDefault(Path.GetFileNameWithoutExtension(path));
    public AudioProperties ReadProperties(string path) => new("aac", 64000, 44100, 1);
}

/// <summary>Microphones that hear what the test says.</summary>
sealed class FakeRecorder : IAudioRecorder
{
    public List<Microphone> All = [new("usb", "USB microphone")];
    public int Channels = 1;
    public readonly List<FakeMicrophone> Opened = new();
    public bool Awake;
    /// <summary>What goes wrong while encoding.</summary>
    public Action<string>? Encoding;
    /// <summary>A sound driver that takes its time: the list comes when this is set.</summary>
    public readonly ManualResetEventSlim Answers = new(true);
    public (string? Default, IReadOnlyList<Microphone> All) Microphones() { Answers.Wait(TimeSpan.FromSeconds(10)); return (All.FirstOrDefault()?.Name, All); }
    /// <summary>The sound system does not answer.</summary>
    public bool Silent;
    public bool HasMicrophone() => Silent ? throw new InvalidOperationException("No sound service") : All.Count > 0;
    public readonly MicrophoneWatchers Watchers = new();
    public IDisposable WatchMicrophones(Action changed) => Watchers.Add(changed);
    /// <summary>These are connected now, and the system says so.</summary>
    public void Connect(params Microphone[] now) { All = [.. now]; Watchers.Tell(); }
    public IMicrophoneCapture Open(string microphoneId, int sampleRate)
    {
        if (All.Count == 0 || (microphoneId.Length > 0 && All.All(m => m.Id != microphoneId))) throw new InvalidOperationException("No such microphone");
        var m = new FakeMicrophone(microphoneId, sampleRate, Channels);
        Opened.Add(m);
        return m;
    }
    public void EncodeM4a(string wav, string target, int bitRate)
    {
        Encoding?.Invoke(target);
        File.WriteAllText(target, $"{RawWav.Length(wav).TotalSeconds:0.0} s at {bitRate}{(Stereo(wav) ? " in stereo" : "")}");
    }
    static bool Stereo(string wav) { using var sound = new RawSound(wav); return sound.Channels == 2; }
    public void KeepAwake(bool on) => Awake = on;
}

/// <summary>Who wants to know when microphones come and go. As under Windows, they hear it on another thread, and several times.</summary>
sealed class MicrophoneWatchers
{
    readonly List<Action> all = new();
    public int Count { get { lock (all) return all.Count; } }
    public IDisposable Add(Action changed) { lock (all) all.Add(changed); return new Watch(() => { lock (all) all.Remove(changed); }); }
    public void Tell() { Action[] now; lock (all) now = [.. all]; Task.Run(() => { foreach (var a in now) for (var i = 0; i < 3; i++) a(); }).Wait(); }
    sealed class Watch(Action end) : IDisposable { public void Dispose() => end(); }
}

sealed class FakeMicrophone(string id, int sampleRate, int channels = 1) : IMicrophoneCapture
{
    public int Channels => channels;
    public string Id => id;
    public int SampleRate => sampleRate;
    public bool Started, Disposed;
    public event Action<ReadOnlyMemory<byte>>? Data;
    public event Action<Exception?>? Ended;
    public void Start() => Started = true;
    public void Dispose() => Disposed = true;
    /// <summary>Half as loud as possible, or silence; the same on all channels.</summary>
    public void Hear(double seconds, short loud = 16384) => Hear(seconds, (_, _) => loud);
    /// <summary>A sample for each moment and channel.</summary>
    public void Hear(double seconds, Func<int, int, short> sample)
    {
        var frames = (int)(seconds * sampleRate);
        var sound = new byte[frames * channels * 2];
        for (var i = 0; i < frames; i++)
            for (var c = 0; c < channels; c++) BitConverter.TryWriteBytes(sound.AsSpan((i * channels + c) * 2), sample(i, c));
        Data?.Invoke(sound);
    }
    public void Unplug() => Ended?.Invoke(new InvalidOperationException("Device gone"));
}

sealed class FakePlayer : IAudioPlayer
{
    public TimeSpan Length = TimeSpan.FromSeconds(60);
    public readonly List<FakePlayback> Opened = new();
    /// <summary>Runs on the background thread that reads a length, before the answer: a file that takes its time.</summary>
    public Action? Reading;
    /// <summary>The length of one recording, where <see cref="Length"/> is not enough.</summary>
    public readonly Dictionary<string, TimeSpan> Lengths = new();
    public TimeSpan Duration(string path) { Reading?.Invoke(); return File.Exists(path) ? Lengths.GetValueOrDefault(Path.GetFileNameWithoutExtension(path), Length) : throw new FileNotFoundException(path); }
    public IAudioPlayback Open(string path) => Open(path, 1);
    public IAudioPlayback Open(string path, double speed) { var p = new FakePlayback(Length, speed); Opened.Add(p); return p; }
}

sealed class FakePlayback(TimeSpan length, double speed) : IAudioPlayback
{
    public double Speed => speed;
    public bool Playing, Disposed;
    public TimeSpan Duration => length;
    public TimeSpan Position { get; set; }
    public IReadOnlyList<Pause> Skips { get; set; } = [];
    public void Play() => Playing = true;
    public void Stop() { Playing = false; Stopped?.Invoke(); }
    public event Action? Stopped;
    public void Dispose() => Disposed = true;
    /// <summary>The recording played to its end.</summary>
    public void Finish() { Playing = false; Position = length; Stopped?.Invoke(); }
}

sealed class FakeTray : ITray
{
#pragma warning disable CS0067   // the tests click the menu instead of the icon
    public event Action? Activated;
#pragma warning restore CS0067
    public bool IsVisible { get; set; } = true;
    public IReadOnlyList<TrayMenuItem> Menu = [];
    public bool Badge, Working, Disposed;
    public string Tooltip = "";
    public readonly List<string> Tooltips = new();
    /// <summary>Every change of "working", in order.</summary>
    public readonly List<bool> WorkingLog = new();
    public readonly List<string> Hints = new();
    public void SetMenu(IReadOnlyList<TrayMenuItem> items) => Menu = items;
    public void SetState(bool newNotes, bool working, string tooltip)
    {
        if (working != Working) WorkingLog.Add(working);
        Badge = newNotes; Working = working; Tooltip = tooltip;
        Tooltips.Add(tooltip);
    }
    public void ShowHint(string title, string text) => Hints.Add(text);
    public void Dispose() => Disposed = true;
}
