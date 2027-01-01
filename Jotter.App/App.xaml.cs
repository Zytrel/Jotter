using Jotter.Core;
using System.Windows;

namespace Jotter.App;

public partial class App : Application
{
    Mutex? single;
    EventWaitHandle? showEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        PlatformServices.Register();
        FocusCue.Register();   // before the first window, so no focus change is missed
        Jotter.Core.Log.Init(Settings.LogPath);
        Jotter.Core.Log.Info("Jotter " + VersionInfo.Text);
        // Unexpected errors: log, tell the user what happened, then close cleanly (tray icon removed, models released).
        DispatcherUnhandledException += (_, a) => { a.Handled = true; Crash("Unhandled UI exception", a.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, a) =>
        {
            if (a.ExceptionObject is Exception ex) Crash("Unhandled background exception", ex);   // the runtime ends the process afterwards
        };

        // Single instance: a second start only asks the running one (maybe hidden in the tray) to show itself, then exits.
        single = new Mutex(true, "Jotter.SingleInstance", out var first);
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Jotter.ShowWindow");
        if (!first)
        {
            showEvent.Set();
            Environment.Exit(0);   // Shutdown() alone still creates the StartupUri window, which then fails without a theme
        }
        // The installer sets this event to end a running Jotter (closing the window may only hide it in the tray).
        var quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Jotter.Quit");
        var t = new Thread(() =>
        {
            while (true)
            {
                if (WaitHandle.WaitAny([showEvent, quitEvent]) == 0)
                    Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ShowFromTray());
                else
                    Dispatcher.BeginInvoke(async () => { if (MainWindow is MainWindow w) await w.QuitAsync(); else Shutdown(); });
            }
        }) { IsBackground = true };
        t.Start();

        var settings = Settings.Load(PlatformServices.Autostart.IsEnabled);
        Theme.Apply(settings.Theme, settings.Look, settings.Colors);
        Theme.WatchSystem();
        base.OnStartup(e);
        // Created here, not via StartupUri: WPF also builds that window for a second instance that is shutting down,
        // before any theme is loaded, and the missing brushes crashed it ('Danger' resource not found).
        new MainWindow(settings).Show();
    }

    int crashing;

    void Crash(string what, Exception ex)
    {
        Jotter.Core.Log.Error(what, ex);
        if (Interlocked.Exchange(ref crashing, 1) == 1) return;   // only one message, even if closing fails as well
        try { MessageBox.Show(CrashReport.Text(ex, Settings.LogPath), "Jotter", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
        try
        {
            Dispatcher.Invoke(() =>
            {
                try { (MainWindow as MainWindow)?.ExitNow(); } catch (Exception closeEx) { Jotter.Core.Log.Error("Closing after the error failed", closeEx); }
                Shutdown(1);
            });
        }
        catch { Environment.Exit(1); }
    }
}
