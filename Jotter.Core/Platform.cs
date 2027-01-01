namespace Jotter.Core;

// The platform-specific parts of a desktop app. Windows implements them in Jotter.App; see also ISecretStore, ITrash and IAudioTools.

/// <summary>"Run at startup".</summary>
public interface IAutostart
{
    bool IsEnabled();
    void Set(bool on);
}

/// <summary>Playback of recordings.</summary>
public interface IAudioPlayer
{
    /// <summary>Length of the recording. Throws when the file cannot be read.</summary>
    TimeSpan Duration(string path);
    /// <summary>Opens the recording, stopped at the start. Throws when it cannot be played.</summary>
    IAudioPlayback Open(string path);
    /// <summary>Opens the recording for playback at another speed (1 = normal, 2 = twice as fast); the pitch stays the same where the platform supports it.</summary>
    IAudioPlayback Open(string path, double speed) => Open(path);
}

/// <summary>One opened recording. Disposing releases the file.</summary>
public interface IAudioPlayback : IDisposable
{
    TimeSpan Duration { get; }
    TimeSpan Position { get; set; }
    /// <summary>The silent stretches to leave out (<see cref="SilenceSkip"/>), also while playing. A player that cannot do it plays them.</summary>
    IReadOnlyList<Pause> Skips { set { } }
    void Play();
    void Stop();
    /// <summary>Raised when playback ends, by itself or through <see cref="Stop"/>.</summary>
    event Action? Stopped;
}

public sealed record TrayMenuItem(string Text, Action Click, bool Checked = false);

/// <summary>The tray (notification area) icon. Disposing removes it.</summary>
public interface ITray : IDisposable
{
    /// <summary>The icon was clicked (not for its menu).</summary>
    event Action? Activated;
    bool IsVisible { get; }
    void SetMenu(IReadOnlyList<TrayMenuItem> items);
    /// <summary>
    /// What the icon shows: the "new notes" mark, and that recordings are processed right now (both can be on together).
    /// The text appears when the pointer rests on the icon.
    /// </summary>
    void SetState(bool newNotes, bool working, string tooltip);
    /// <summary>A short notification next to the icon.</summary>
    void ShowHint(string title, string text);
}

/// <summary>Graphics card name and video memory.</summary>
public sealed record GpuInfo(string Name, long VramMb);

public interface IGpuDetector
{
    /// <summary>The adapter with the most video memory; null if nothing can be read. Never throws.</summary>
    GpuInfo? Detect();
}

/// <summary>
/// How a downloaded update is installed on this platform: which release asset belongs to it and how it is started.
/// Windows: the Inno Setup installer. Other platforms: no self-install (the package manager or the release page does it).
/// </summary>
public interface IUpdateInstaller
{
    /// <summary>File name of the release asset for this platform (checked before anything is downloaded).</summary>
    System.Text.RegularExpressions.Regex AssetName { get; }
    /// <summary>Starts the verified installer; the caller closes the app afterwards.</summary>
    void Start(string path);
}

/// <summary>
/// What a recording would need: its loudness outline for the waveform, the normalizing gain (1 = already even) and the part
/// to keep after trimming (null = nothing to cut). <see cref="GainTrimmed"/> is the gain when the silence is cut off in the
/// same edit: then only the peaks of the part that stays limit it.
/// </summary>
public sealed record AudioAnalysis(float[] Peaks, double Gain, (double Start, double End)? Keep, int Thumps = 0)
{
    public double GainTrimmed { get; init; } = Gain;
    /// <summary>Where nobody speaks for a while, for the band behind the waveform.</summary>
    public IReadOnlyList<Pause> Pauses { get; init; } = [];
    /// <summary>What "Skip silence during playback" leaves out.</summary>
    public IReadOnlyList<Pause> Skips { get; init; } = [];
}

/// <summary>What the audio stream of a recording says about itself; null for what it does not tell.</summary>
public sealed record AudioProperties(string? Codec, long? BitsPerSecond, int? SampleRate, int? Channels);

/// <summary>What the view of a note measures on its recording, and the record of the edits made to it.</summary>
public interface IAudioLab
{
    /// <summary>The receipts of the edits (normalized, trimmed, de-clicked, noise removed) and the kept originals.</summary>
    AudioEditHistory History { get; }
    /// <summary>The measurements kept on disk, so a note is not decoded again after every start.</summary>
    AnalysisStore Store { get; }
    /// <summary>
    /// Decodes the whole file (call off the UI thread). <paramref name="slices"/> sets the waveform resolution; returns null
    /// when <paramref name="cancelled"/> says so. <paramref name="findThumps"/> also counts the thumps; with
    /// <paramref name="declick"/> the gain and the part to keep are measured as they will be after the thumps are turned down.
    /// With <paramref name="aside"/> the recording is measured from a copy: the file itself is only open for the moment the
    /// copy takes, and a rename goes through even then. For reading while a run works on the folder.
    /// </summary>
    AudioAnalysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false, bool aside = false);
    /// <summary>
    /// What <see cref="Analyze"/> answers for a recording that was measured before; null when it was not. Never opens the
    /// recording: quick enough for the moment a note is shown.
    /// </summary>
    AudioAnalysis? Known(string path, int slices, bool declick = false, bool findThumps = false);
    /// <summary>Reads the stream as it is stored, not as it is decoded for playback. Blocks: call off the UI thread.</summary>
    AudioProperties ReadProperties(string path);
}
