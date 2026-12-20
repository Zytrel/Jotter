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
    /// <summary>Shows or clears the "new notes" mark on the icon.</summary>
    void SetBadge(bool on, string tooltip);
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
