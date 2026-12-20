using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jotter.App;

/// <summary>
/// Windows shows a window before WPF has drawn into it: a short white flash, glaring with the dark theme. This happens when
/// a window opens (also the very first time) and again when a hidden one is shown (from the tray). The window stays cloaked
/// (there, but not shown by the desktop window manager) from the moment its handle exists until it was really drawn.
/// </summary>
static class NoWhiteFlash
{
    const int DwmwaCloak = 13;
    const int DwmwaUseImmersiveDarkMode = 20;
    const int DwmwaCaptionColor = 35;
    const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>Call in the window's constructor.</summary>
    public static void Apply(Window window)
    {
        var handle = IntPtr.Zero;
        EventHandler? frame = null;
        // Fallback: a window must never stay invisible, even if the expected event does not come. Generous, because after a long
        // time in the tray Windows has trimmed the process memory and the first draw can take well over a second (an early
        // reveal would show exactly the unfinished window this class hides).
        var fallback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };

        void StopWaiting()
        {
            fallback.Stop();
            if (frame != null) CompositionTarget.Rendering -= frame;
            frame = null;
        }
        void Reveal() { StopWaiting(); Cloak(handle, false); }
        fallback.Tick += (_, _) => Reveal();

        // Waits until the window was drawn: ContentRendered only says that WPF handed the first frame to the render thread,
        // not that it was presented, so this counts frames (Rendering can fire several times for one frame, only a new
        // rendering time counts), lets layout and bindings queued by the show run (idle), then waits for two more frames.
        void RevealWhenDrawn()
        {
            StopWaiting();
            var frames = 0;
            var last = TimeSpan.MinValue;
            var idleQueued = false;
            frame = (_, args) =>
            {
                var time = (args as RenderingEventArgs)?.RenderingTime ?? TimeSpan.Zero;
                if (time == last) return;
                last = time;
                if (++frames < 3 || idleQueued) return;
                idleQueued = true;
                window.UpdateLayout();
                window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
                {
                    if (frame == null) return;   // stopped meanwhile (hidden again, or revealed by the fallback)
                    var after = 0;
                    var again = frame;
                    frame = (_, _) => { if (++after >= 2) Reveal(); };
                    CompositionTarget.Rendering -= again;
                    CompositionTarget.Rendering += frame;
                });
            };
            CompositionTarget.Rendering += frame;
            fallback.Start();
        }

        window.SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(window).Handle;
            Cloak(handle, true);
            DarkTitleBar(handle);
        };
        Action onTheme = () => DarkTitleBar(handle);
        Theme.Changed += onTheme;
        window.Closed += (_, _) => { StopWaiting(); Theme.Changed -= onTheme; };
        window.IsVisibleChanged += (_, _) =>
        {
            if (handle == IntPtr.Zero) return;
            if (!window.IsVisible)
            {
                StopWaiting();
                Cloak(handle, true);   // stays cloaked while hidden, so showing it again starts cloaked
            }
            else if (frame == null)
            {
                DarkTitleBar(handle);
                RevealWhenDrawn();   // every show, the first one too
            }
        };
        // Create the handle now, so the window is cloaked before it can be shown at all (the first show used to be unprotected
        // until SourceInitialized ran inside Show).
        new WindowInteropHelper(window).EnsureHandle();
    }

    /// <summary>A dark title bar for the dark theme, set before the first frame (a light bar would flash otherwise).</summary>
    static void DarkTitleBar(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        var value = Theme.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));   // not supported before Windows 10 1809: stays light
        // Windows 11 can colour the bar: the theme's own background and text instead of the system's grey (ignored before Windows 11).
        Colour(handle, DwmwaCaptionColor, "Bg");
        Colour(handle, DwmwaTextColor, "Text");
    }

    static void Colour(IntPtr handle, int attribute, string brush)
    {
        if (Application.Current?.TryFindResource(brush) is not SolidColorBrush { Color: var c }) return;
        var value = c.R | c.G << 8 | c.B << 16;   // COLORREF: 0x00BBGGRR
        _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
    }

    static void Cloak(IntPtr handle, bool on)
    {
        var value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaCloak, ref value, sizeof(int));   // a failure only means the flash stays
    }
}
