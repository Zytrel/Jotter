using Avalonia;
using Avalonia.Media;
using Jotter.Core;
using Jotter.Linux;

namespace Jotter.App;

static class Program
{
    /// <summary>Held while Jotter runs; null in the tests.</summary>
    public static SingleInstance? Instance { get; private set; }

    [STAThread]
    static int Main(string[] args)
    {
        PlatformServices.Register();
        Log.Init(Settings.LogPath);
        // A second start only asks the running one (maybe hidden in the tray) to show itself, then ends.
        using var instance = SingleInstance.Claim();
        if (instance == null) return 0;
        Instance = instance;
        Log.Info("Jotter " + VersionInfo.Text);
        try { return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args); }
        catch (Exception ex) { Log.Error("Jotter could not start", ex); Console.Error.WriteLine(ex); return 1; }
    }

    /// <summary>The writing of the windows, like the one of Windows (see Fonts/).</summary>
    public const string Font = "avares://Jotter/Fonts#Jotter UI";

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        // The name windows and the tray go by; a .desktop file with this name gives them their icon.
        .With(new X11PlatformOptions { WmClass = "Jotter" })
        .With(new FontManagerOptions { DefaultFamilyName = Font });
}
