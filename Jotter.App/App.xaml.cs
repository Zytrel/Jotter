using System.Threading;
using System.Windows;

namespace Jotter.App;

public partial class App : Application
{
    Mutex? single;
    EventWaitHandle? showEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        Jotter.Core.Log.Init(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "jotter.log"));
        Jotter.Core.Log.Info("Jotter " + VersionInfo.Text);
        DispatcherUnhandledException += (_, a) => Jotter.Core.Log.Error("Unhandled UI exception", a.Exception);

        // Single instance: a second start only asks the running one (maybe hidden in the tray) to show itself, then exits.
        single = new Mutex(true, "Jotter.SingleInstance", out var first);
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Jotter.ShowWindow");
        if (!first)
        {
            showEvent.Set();
            Shutdown();
            return;
        }
        var t = new Thread(() =>
        {
            while (showEvent.WaitOne())
                Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ShowFromTray());
        }) { IsBackground = true };
        t.Start();

        Theme.Apply(Settings.Load().Theme);
        Theme.WatchSystem();
        base.OnStartup(e);
    }
}
