using System.Windows;

namespace Jotter.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Theme must be in place before the main window (StartupUri) is created.
        Theme.Apply(Settings.Load().Theme);
        Theme.WatchSystem();
        base.OnStartup(e);
    }
}
