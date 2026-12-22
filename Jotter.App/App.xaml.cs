using System.Threading;
using Jotter.Core;
using Jotter.Local;
using System.IO;
using System.Windows;

namespace Jotter.App;

public partial class App : Application
{
    Mutex? single;
    EventWaitHandle? showEvent;

    /// <summary>The last run ended in the middle of work on the graphics card (driver failure, or killed): this one leaves the card alone.</summary>
    public static bool CardFailedLastTime { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        PlatformServices.Register();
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
        CardFailedLastTime = GpuMarker.Init(Path.Combine(Path.GetDirectoryName(Settings.LogPath)!, "gpu-running"));
        if (CardFailedLastTime) Jotter.Core.Log.Error("The last run ended while the graphics card was working: using the CPU this time");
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

        Theme.Apply(Settings.Load(PlatformServices.Autostart.IsEnabled).Theme);
        Theme.WatchSystem();
        base.OnStartup(e);
        // Created here, not via StartupUri: WPF also builds that window for a second instance that is shutting down,
        // before any theme is loaded, and the missing brushes crashed it ('Danger' resource not found).
        new MainWindow().Show();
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
