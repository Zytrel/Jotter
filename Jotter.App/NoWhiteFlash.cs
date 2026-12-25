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
        fallback.Tick += (_, _) => { Jotter.Core.Log.Info($"Window \"{window.Title}\" shown after {fallback.Interval.TotalSeconds:0} s without a finished first frame"); Reveal(); };

        // Waits until the window was drawn: ContentRendered only says that WPF handed the first frame to the render thread,
        // not that it was presented, so this counts frames (Rendering can fire several times for one frame, only a new
        // rendering time counts), lets layout and bindings queued by the show run (idle), then waits for two more frames.
        // Those frames are counted on the UI thread as well. At the first start, with nothing loaded yet, the render thread
        // still sets up the graphics card while they pass, so the window came up white for about 100 ms. That is why the
        // window's own picture decides in the end: it stays cloaked as long as nothing has arrived in it.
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
                    frame = (_, _) => { if (++after >= 2 && !IsBlank(handle)) Reveal(); };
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

    /// <summary>
    /// True while the inside of the window is one single colour: WPF has not presented anything yet (every window of Jotter has
    /// text in it). Also works for a cloaked window. If the picture cannot be read, the window counts as drawn.
    /// </summary>
    internal static bool IsBlank(IntPtr handle)
    {
        if (!GetClientRect(handle, out var size) || size.Right <= 0 || size.Bottom <= 0) return false;
        var pixels = new int[size.Right * size.Bottom];
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, size.Right, size.Bottom);
        try
        {
            var old = SelectObject(dc, bitmap);
            var printed = PrintWindow(handle, dc, PwClientOnly | PwRenderFullContent);
            SelectObject(dc, old);   // GetDIBits needs the bitmap free
            var info = new BitmapInfo { Size = 40, Width = size.Right, Height = -size.Bottom, Planes = 1, BitCount = 32 };
            if (!printed || GetDIBits(screen, bitmap, 0, (uint)size.Bottom, pixels, ref info, 0) == 0) return false;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(dc);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }
        var first = pixels[0] & 0xFFFFFF;
        foreach (var p in pixels) if ((p & 0xFFFFFF) != first) return false;
        return true;
    }

    const uint PwClientOnly = 1, PwRenderFullContent = 2;

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }

    /// <summary>BITMAPINFO: the header and room for one colour entry (not used with 32 bits).</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant, Colors;
    }

    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] int[] bits, ref BitmapInfo info, uint usage);

    static void Cloak(IntPtr handle, bool on)
    {
        var value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaCloak, ref value, sizeof(int));   // a failure only means the flash stays
    }
}
