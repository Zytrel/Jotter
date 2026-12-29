using Jotter.Core;
using Jotter.Local;

namespace Jotter.Desktop;

/// <summary>
/// What differs between the systems a desktop Jotter runs on. Windows implements it in Jotter.App. Secrets, the trash and the
/// installer of updates are registered with Core directly (SecretStores, Trash, UpdateChecker.Installer).
/// </summary>
public interface IDesktopPlatform
{
    IAutostart Autostart { get; }
    IAudioPlayer AudioPlayer { get; }
    /// <summary>The graphics card of this computer; null if nothing can be read.</summary>
    GpuInfo? Gpu { get; }
    /// <summary>The graphics card runtime for the local models.</summary>
    IGpuBackend GpuBackend { get; }
    IAudioLab AudioLab { get; }
    IAudioRecorder Recorder { get; }
    /// <summary>Starts the process that runs the local models.</summary>
    HostLauncher ModelHelper { get; }
    /// <param name="declick">Edits also turn down thumps.</param>
    /// <param name="denoise">Edits also turn down steady background noise.</param>
    IAudioTools CreateAudioTools(bool declick = false, bool denoise = false);
    ITray CreateTray();
    /// <summary>Opens a folder in the file manager. Throws when that fails.</summary>
    void OpenFolder(string path);
    /// <summary>Opens a web page in the browser. Throws when that fails.</summary>
    void OpenUrl(string url);
}
