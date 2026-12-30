using System.Diagnostics;
using System.IO;
using Jotter.Core;
using Jotter.Local;

namespace Jotter.App;

/// <summary>The Windows implementations of the platform-specific parts (see Jotter.Core and Jotter.Desktop).</summary>
static class PlatformServices
{
    public static IAutostart Autostart { get; internal set; } = new WindowsAutostart();   // set by the window tests only
    public static IAudioPlayer AudioPlayer { get; } = new NAudioPlayer();
    public static IGpuDetector Gpu { get; } = new WindowsGpuDetector();
    /// <summary>The graphics card runtime for the local models.</summary>
    public static IGpuBackend GpuBackend { get; } = new VulkanBackend(() => Gpu.Detect()?.VramMb);
    /// <summary>All of them together, for the part of the app that knows no Windows.</summary>
    public static IDesktopPlatform Windows { get; } = new WindowsPlatform();

    /// <summary>Registers what Core itself uses. Call once, before anything else.</summary>
    public static void Register()
    {
        SecretStores.Current = new DpapiSecretStore();
        Trash.Current = new RecycleBin();
        UpdateChecker.Installer = new InnoSetupInstaller();
    }

    sealed class WindowsPlatform : IDesktopPlatform
    {
        public IAutostart Autostart => PlatformServices.Autostart;
        public IAudioPlayer AudioPlayer => PlatformServices.AudioPlayer;
        public GpuInfo? Gpu { get; } = PlatformServices.Gpu.Detect();
        public IGpuBackend GpuBackend => PlatformServices.GpuBackend;
        public IAudioLab AudioLab { get; } = new WindowsAudioLab();
        public IAudioRecorder Recorder { get; } = new WindowsRecorder();
        public HostLauncher ModelHelper { get; } = cpuOnly => new HostProcess(Path.Combine(AppContext.BaseDirectory, HostProcess.Program), cpuOnly);
        public IAudioTools CreateAudioTools(bool declick = false, bool denoise = false) => new AudioTools { Declick = declick, Denoise = denoise };
        public ITray CreateTray() => new NotifyIconTray();
        public void OpenFolder(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        public void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    sealed class WindowsAudioLab : IAudioLab
    {
        public AudioEditHistory History => AudioTools.History;
        public AnalysisStore Store => AudioTools.Store;
        public AudioAnalysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false, bool aside = false) =>
            AudioTools.Analyze(path, slices, cancelled, declick, findThumps, aside);
        public AudioAnalysis? Known(string path, int slices, bool declick = false, bool findThumps = false) =>
            AudioTools.Known(new FileInfo(path), slices, declick, findThumps);
        public AudioProperties ReadProperties(string path) => WindowsAudioProperties.Read(path);
    }
}
