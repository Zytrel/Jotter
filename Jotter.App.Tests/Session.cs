using System.IO;
using System.Windows.Controls;
using Jotter.Local;
using Jotter.Tests;

namespace Jotter.App.Tests;

/// <summary>
/// One start of Jotter for a test: its own audio folder and its own data folder, the real main window on top. Disposing
/// closes the window (and its tray icon) and puts language and theme back.
/// </summary>
sealed class Session : IDisposable
{
    public readonly string Folder, Data;
    public readonly Settings Settings;
    public readonly TestPlatform Platform = new();
    public MainWindow? W;

    public Session(WpfApp app)
    {
        var root = Directory.CreateDirectory(Path.Combine(app.Root, Guid.NewGuid().ToString("N")[..8])).FullName;
        Folder = Directory.CreateDirectory(Path.Combine(root, "notes")).FullName;
        Data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        // An installation that is in use: folder chosen, first-start notice seen. Nothing here may ask the internet.
        Settings = new Settings
        {
            Folder = Folder, AlphaNoticeShown = true, CheckForUpdates = false, CheckModelUpdates = false, UseLlm = false,
            NormalizeAudio = false, TrimSilence = false, DeclickAudio = false, BackupOriginals = false, CloseAction = "exit",
        };
    }

    /// <summary>The app after its start: window shown, folder listed.</summary>
    public async Task<MainWindow> Start()
    {
        var w = W = new MainWindow(Settings, Platform, Data);
        w.Show();
        await Ui.Until(() => w.IsLoaded && w.StatusText.Text.Length > 0 && (Settings.Folder.Length == 0 || w.NotesList.ItemsSource != null), "the window has loaded and listed the folder");
        await Ui.Settle();
        return w;
    }

    public void Dispose()
    {
        // A test that ends with an edit that was not saved: the window asks before it closes.
        var edits = Ui.Expect<JotterMessage>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("DiscardChanges"))));
        try { W?.ExitNow(); } catch (InvalidOperationException) { /* closed already */ }
        finally { edits.Came(); }
        Strings.Language = "en";
        Theme.Apply("dark", "classic", new AppColors());
    }

    /// <summary>A note in the audio folder: a short, nearly silent recording and its transcript.</summary>
    public string Note(string name, string? transcript = "Some words.", bool audio = true)
    {
        if (audio) Wav.Write(Path.Combine(Folder, name + ".wav"), 12);
        if (transcript != null) File.WriteAllText(Path.Combine(Folder, name + ".txt"), transcript);
        return name;
    }

    public string Text(string name) => File.ReadAllText(Path.Combine(Folder, name + ".txt"));
    public string[] Files() => Directory.GetFiles(Folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();
    public Settings Saved() => System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(Data, "settings.json")))!;

    /// <summary>The row of a note in the list, as it is drawn.</summary>
    public ListBoxItem Row(string name)
    {
        var list = W!.NotesList;
        list.UpdateLayout();
        return list.ItemContainerGenerator.ContainerFromItem(name) as ListBoxItem
            ?? Ui.All<ListBoxItem>(list).FirstOrDefault(i => i.DataContext as string == name)
            ?? throw new InvalidOperationException($"The list draws no row for \"{name}\"; it holds: {string.Join(", ", list.Items.Cast<string>())}");
    }

    /// <summary>The star of a row. It is only drawn while the mouse is over the row or the star is set, but it is always there.</summary>
    public Button Star(string name) => RowButton(name, "StarAdd", "StarRemove");
    /// <summary>The bin of a row (shown while the mouse is over a row without a star).</summary>
    public Button Bin(string name) => RowButton(name, "Delete");

    Button RowButton(string name, params string[] tips)
    {
        var said = tips.Select(t => Strings.Get(t)).ToArray();
        return Ui.All<Button>(Row(name)).First(b => said.Contains(System.Windows.Automation.AutomationProperties.GetName(b)));
    }

    public string[] Listed() => W!.NotesList.Items.Cast<string>().ToArray();

    /// <summary>A model helper in this process that "hears" this text in every recording.</summary>
    public static IHostLink Hears(string text) => new HostedModelTests.FakeHost((_, _, _) =>
        Task.FromResult(new HostMessage { Op = "result", Text = text, Model = nameof(SpeechModel.Small) }));

    /// <summary>A model helper that takes a recording and never answers.</summary>
    public static IHostLink NeverAnswers() => new HostedModelTests.FakeHost((_, _, _) => new TaskCompletionSource<HostMessage>().Task);
}

/// <summary>
/// This computer as the window sees it: the real sound, audio tools, waveform and tray icon of Windows. Stand-ins only where
/// the real thing would be slow or reach outside the test: the model helper (a fake in this process, no models needed), no
/// graphics card, and folders and links are noted instead of opened.
/// </summary>
sealed class TestPlatform : IDesktopPlatform
{
    readonly IDesktopPlatform windows = PlatformServices.Windows;
    /// <summary>The model helper of the next start; without one, starting it fails the test.</summary>
    public Func<IHostLink>? Helper;
    public int HelperStarts;
    public SpyTray? Tray;
    public readonly List<string> Opened = new();

    public IAutostart Autostart => PlatformServices.Autostart;
    public IAudioPlayer AudioPlayer => windows.AudioPlayer;
    public GpuInfo? Gpu => null;
    public IGpuBackend GpuBackend { get; } = new NoCard();
    public IAudioLab AudioLab => windows.AudioLab;
    /// <summary>A microphone that hears what the test says; the files are encoded by the real Windows encoder.</summary>
    public readonly TestRecorder Recorder = new();
    IAudioRecorder IDesktopPlatform.Recorder => Recorder;
    public HostLauncher ModelHelper => _ =>
    {
        HelperStarts++;
        return Helper?.Invoke() ?? throw new InvalidOperationException("This test does not expect a model helper.");
    };
    public IAudioTools CreateAudioTools(bool declick = false, bool denoise = false) => windows.CreateAudioTools(declick, denoise);
    public ITray CreateTray() => Tray = new SpyTray(windows.CreateTray());
    public void OpenFolder(string path) => Opened.Add(path);
    public void OpenUrl(string url) => Opened.Add(url);

    sealed class NoCard : IGpuBackend
    {
        public string Name => "none";
        public string? FindProblem() => null;
        public bool IsLoadedRuntime(string loadedLibrary) => false;
        public bool PreferCpu(GpuInfo? gpu) => true;
        public bool HasRoom(long neededMb) => true;
        public void PrepareTextModel() { }
    }
}

/// <summary>Records without a real microphone, and encodes the way Jotter does under Windows.</summary>
sealed class TestRecorder : IAudioRecorder
{
    readonly WindowsRecorder windows = new();
    public readonly List<FakeMicrophone> Opened = new();
    public int Channels = 1;
    public (string? Default, IReadOnlyList<Microphone> All) Microphones() => ("USB microphone", [new("usb", "USB microphone")]);
    bool connected = true;
    readonly MicrophoneWatchers watchers = new();
    /// <summary>Plugs the microphone in or out.</summary>
    public bool Connected { get => connected; set { connected = value; watchers.Tell(); } }
    public bool HasMicrophone() => connected;
    public IDisposable WatchMicrophones(Action changed) => watchers.Add(changed);
    public IMicrophoneCapture Open(string microphoneId, int sampleRate)
    {
        var m = new FakeMicrophone(microphoneId, sampleRate, Channels);
        Opened.Add(m);
        return m;
    }
    public void EncodeM4a(string wav, string target, int bitRate) => windows.EncodeM4a(wav, target, bitRate);
    public void KeepAwake(bool on) { }

    /// <summary>Something like speech for the level display: louder and quieter, with breaks.</summary>
    public void Speak(int seconds)
    {
        var random = new Random(3);
        for (var i = 0; i < seconds * 10; i++)
            Opened[^1].Hear(0.1, (short)(Math.Abs(Math.Sin(i / 7.0)) * random.Next(4000, 26000) + 200));
    }
}

/// <summary>The real tray icon, with a look at what the app told it. Its menu is clicked by the tests, and no balloon pops up.</summary>
sealed class SpyTray(ITray real) : ITray
{
    public IReadOnlyList<TrayMenuItem> Menu = [];
    public bool Badge, Working, Disposed;
    public string Tooltip = "";
    public readonly List<string> Hints = new();

    public event Action? Activated { add => real.Activated += value; remove => real.Activated -= value; }
    public bool IsVisible => real.IsVisible;
    public void SetMenu(IReadOnlyList<TrayMenuItem> items) { Menu = items; real.SetMenu(items); }
    public void SetState(bool newNotes, bool working, string tooltip) { Badge = newNotes; Working = working; Tooltip = tooltip; real.SetState(newNotes, working, tooltip); }
    public void ShowHint(string title, string text) => Hints.Add(text);
    public void Dispose() { Disposed = true; real.Dispose(); }
}

/// <summary>Writes test recordings: 16 kHz mono, a hiss far too quiet to hear, so playing them in a test disturbs nobody.</summary>
static class Wav
{
    public static void Write(string path, int seconds)
    {
        var random = new Random(7);
        Write(path, seconds, 16000, _ => (short)random.Next(-20, 21));   // about -64 dBFS
    }

    /// <summary>A quiet tone, for tests that edit the sound and do not play it.</summary>
    public static void WriteTone(string path, int seconds, int rate) =>
        Write(path, seconds, rate, i => (short)(1500 * Math.Sin(2 * Math.PI * 440 * i / rate)));

    static void Write(string path, int seconds, int rate, Func<int, short> sample)
    {
        var samples = rate * seconds;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples * 2);
        for (var i = 0; i < samples; i++) w.Write(sample(i));
    }
}
