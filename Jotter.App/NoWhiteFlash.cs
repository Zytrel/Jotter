using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Jotter.App;

/// <summary>
/// Windows shows a new window before WPF has drawn into it: a short white flash, glaring with the dark theme. The window
/// stays cloaked (there, but not shown by the desktop window manager) until its first frame is drawn.
/// </summary>
static class NoWhiteFlash
{
    const int DwmwaCloak = 13;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>Call in the window's constructor.</summary>
    public static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            Cloak(handle, true);
            // Fallback: a window must never stay invisible, even if the event below does not come (e.g. hidden to the tray at once).
            var fallback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            void Reveal() { fallback.Stop(); Cloak(handle, false); }
            fallback.Tick += (_, _) => Reveal();
            window.ContentRendered += (_, _) => Reveal();
            fallback.Start();
        };
    }

    static void Cloak(IntPtr handle, bool on)
    {
        var value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaCloak, ref value, sizeof(int));   // a failure only means the flash stays
    }
}
