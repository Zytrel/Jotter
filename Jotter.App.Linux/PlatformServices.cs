using Jotter.Core;
using Jotter.Linux;
using Jotter.Local;

namespace Jotter.App;

/// <summary>The Linux implementations of the platform-specific parts (see Jotter.Core and Jotter.Desktop).</summary>
static class PlatformServices
{
    public static IAutostart Autostart { get; internal set; } = new LinuxAutostart();   // set by the window tests only
    public static IAudioPlayer AudioPlayer { get; } = new PulsePlayer();
    public static LinuxGpuDetector Gpu { get; } = new();
    /// <summary>The graphics card runtime for the local models.</summary>
    public static IGpuBackend GpuBackend { get; } = new VulkanBackend(() => Gpu.Detect()?.VramMb);
    /// <summary>All of them together, for the part of the app that knows no Linux.</summary>
    public static IDesktopPlatform Linux { get; } = new LinuxPlatform();

    /// <summary>Registers what Core itself uses. Call once, before anything else. Updates are not installed by Jotter: no installer.</summary>
    public static void Register()
    {
        Strings.ForLinux = true;
        SecretStores.Current = new KeyringSecretStore();
        Trash.Current = new FreedesktopTrash();
        VideoMemory.OtherSystem = Gpu.UsedMb;
    }

    sealed class LinuxPlatform : IDesktopPlatform
    {
        readonly Lazy<GpuInfo?> gpu = new(() => PlatformServices.Gpu.Detect());
        public IAutostart Autostart => PlatformServices.Autostart;
        public IAudioPlayer AudioPlayer => PlatformServices.AudioPlayer;
        public GpuInfo? Gpu => gpu.Value;
        public IGpuBackend GpuBackend => PlatformServices.GpuBackend;
        public IAudioLab AudioLab { get; } = new LinuxAudioLab();
        public IAudioRecorder Recorder { get; } = new PulseRecorder();
        public HostLauncher ModelHelper { get; } = cpuOnly => new HostProcess(Path.Combine(AppContext.BaseDirectory, HostProcess.Program), cpuOnly);
        public IAudioTools CreateAudioTools(bool declick = false, bool denoise = false) => new LinuxAudioTools { Declick = declick, Denoise = denoise };
        public ITray CreateTray() => new StatusTray();
        public void OpenFolder(string path) => Opener.Open(path);
        public void OpenUrl(string url) => Opener.Open(url);
    }
}
