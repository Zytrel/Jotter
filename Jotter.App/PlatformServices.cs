using Jotter.Core;
using Jotter.Local;

namespace Jotter.App;

/// <summary>The Windows implementations of the platform-specific parts (see Jotter.Core).</summary>
static class PlatformServices
{
    public static IAutostart Autostart { get; } = new WindowsAutostart();
    public static IAudioPlayer AudioPlayer { get; } = new NAudioPlayer();
    public static IGpuDetector Gpu { get; } = new WindowsGpuDetector();
    /// <summary>The graphics card runtime for the local models.</summary>
    public static IGpuBackend GpuBackend { get; } = new VulkanBackend(() => Gpu.Detect()?.VramMb);
    public static IAudioTools CreateAudioTools(bool declick = false) => new AudioTools { Declick = declick };
    public static ITray CreateTray() => new NotifyIconTray();

    /// <summary>Registers what Core itself uses. Call once, before anything else.</summary>
    public static void Register()
    {
        SecretStores.Current = new DpapiSecretStore();
        Trash.Current = new RecycleBin();
        UpdateChecker.Installer = new InnoSetupInstaller();
    }
}
