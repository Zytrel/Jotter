using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Jotter.Core;
using Jotter.Linux;

namespace Jotter.App;

public class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ApplyTextMenuLanguage();
    }

    /// <summary>The words of the right-click menu of text boxes.</summary>
    internal static void ApplyTextMenuLanguage()
    {
        if (Current is not { } app) return;
        foreach (var key in new[] { "TextCut", "TextCopy", "TextPaste" }) app.Resources[key] = Strings.Get(key);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Program.Instance is { } instance)
        {
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;   // the window may be hidden in the tray
            Dispatcher.UIThread.UnhandledException += (_, a) => { a.Handled = true; Crash("Unhandled UI exception", a.Exception); };
            AppDomain.CurrentDomain.UnhandledException += (_, a) =>
            {
                if (a.ExceptionObject is Exception ex) Crash("Unhandled background exception", ex);   // the runtime ends the process afterwards
            };
            var settings = Settings.Load(PlatformServices.Autostart.IsEnabled);
            Motion.ReadSetting();
            Theme.Apply(settings.Theme, settings.Look, settings.Colors);
            Theme.WatchSystem();
            window = new MainWindow(settings);
            window.Closed += (_, _) => desktop.Shutdown();
            instance.ShowRequested += () => Dispatcher.UIThread.Post(() => window?.ShowFromTray());
            // A logout or a "kill" ends it like "Exit": a run stops cleanly, a recording is saved.
            quit = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, c =>
            {
                c.Cancel = true;
                Dispatcher.UIThread.Post(async () => { if (window != null) await window.QuitAsync(); });
            });
            window.Show();
        }
        base.OnFrameworkInitializationCompleted();
    }

    MainWindow? window;
    IDisposable? quit;
    int crashing;

    /// <summary>Unexpected errors: log, tell the user what happened, then close cleanly (tray icon removed, models released).</summary>
    void Crash(string what, Exception ex)
    {
        Log.Error(what, ex);
        if (Interlocked.Exchange(ref crashing, 1) == 1) return;   // only one message, even if closing fails as well
        async Task Tell()
        {
            try { await JotterMessage.AskAsync(window, CrashReport.Text(ex, Settings.LogPath)); } catch (Exception e) { Log.Error("The message about the error failed", e); }
            try { window?.ExitNow(); } catch (Exception e) { Log.Error("Closing after the error failed", e); }
            (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(1);
        }
        if (Dispatcher.UIThread.CheckAccess()) { _ = Tell(); return; }
        // On another thread the process ends when this returns.
        try { Dispatcher.UIThread.InvokeAsync(Tell).Wait(TimeSpan.FromMinutes(5)); } catch { Environment.Exit(1); }
    }
}
