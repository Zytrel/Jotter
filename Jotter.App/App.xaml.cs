using System.Windows;

namespace Jotter.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Theme must be in place before the main window (StartupUri) is created.
        Jotter.Core.Log.Init(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "jotter.log"));
        DispatcherUnhandledException += (_, a) => Jotter.Core.Log.Error("Unhandled UI exception", a.Exception);
        Theme.Apply(Settings.Load().Theme);
        Theme.WatchSystem();
        base.OnStartup(e);
    }
}
