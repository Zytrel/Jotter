using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jotter.App;

/// <summary>
/// Windows shows a window before WPF has drawn into it: a short white flash, glaring with the dark theme. This happens when
/// a window opens and again when a hidden one is shown (from the tray). The window stays cloaked (there, but not shown by
/// the desktop window manager) until it is drawn.
/// </summary>
static class NoWhiteFlash
{
    const int DwmwaCloak = 13;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>Call in the window's constructor.</summary>
    public static void Apply(Window window)
    {
        var handle = IntPtr.Zero;
        var hidden = false;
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

        window.SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(window).Handle;
            Cloak(handle, true);
            fallback.Start();
        };
        window.ContentRendered += (_, _) => Reveal();   // first time only
        window.IsVisibleChanged += (_, _) =>
        {
            if (handle == IntPtr.Zero) return;
            StopWaiting();
            if (!window.IsVisible)
            {
                hidden = true;
                Cloak(handle, true);   // stays cloaked while hidden, so showing it again starts cloaked
            }
            else if (hidden)
            {
                // Shown again: ContentRendered does not come a second time. Wait until two frames were drawn.
                // Rendering can fire several times for one frame, so only frames with a new rendering time count. After the
                // frames, layout/bindings queued by the show must have run (idle), then one more frame is drawn.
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
        };
    }

    static void Cloak(IntPtr handle, bool on)
    {
        var value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaCloak, ref value, sizeof(int));   // a failure only means the flash stays
    }
}
