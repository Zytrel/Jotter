using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Jotter.Core;
using Jotter.Linux;

namespace Jotter.App;

/// <summary>
/// The icon in the panel of the desktop (StatusNotifierItem: KDE, Xfce, Cinnamon and others; GNOME needs the extension
/// "AppIndicator"). The same pictures as on Windows: a feather that fades to gold and back while recordings are processed, and a
/// green dot for new notes.
/// </summary>
public sealed class StatusTray : ITray
{
    internal const int GoldSteps = 16;
    const int Size = 32;   // panels scale it to what they need
    static readonly TimeSpan FadePeriod = TimeSpan.FromMilliseconds(2400);   // to gold and back

    readonly TrayIcon icon;
    readonly TrayIcons icons = [];
    readonly Dictionary<(int Gold, bool Dot), WindowIcon> made = [];   // for the panel that is there now
    readonly DispatcherTimer pulse;   // runs only while the feather fades
    // The fade follows the clock, not the number of ticks: a tick that comes late (busy UI thread) skips ahead instead of
    // stretching the fade, which looked jerky.
    readonly System.Diagnostics.Stopwatch fade = new();
    TimeSpan fadeShift;   // added to the stopwatch: lets the fade turn back early without a jump
    TimeSpan FadeTime => fade.Elapsed + fadeShift;
    TimeSpan fadeEnd;   // work is over: the fade runs on to here (its next return to the plain feather) and stops
    int level;          // the step towards gold that is shown, 0 = plain
    bool panelLight, badgeOn, working, disposed;

    public event Action? Activated;

    public StatusTray()
    {
        panelLight = Theme.PanelIsLight;
        icon = new TrayIcon { ToolTipText = "Jotter", Icon = Picture(0, false) };
        icon.Clicked += (_, _) => Activated?.Invoke();
        icons.Add(icon);
        TrayIcon.SetIcons(Application.Current!, icons);
        Theme.Changed += RefreshTheme;
        pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        pulse.Tick += (_, _) => FadeTick();
    }

    /// <summary>
    /// There is a panel that shows the icon. Asked anew each time: a desktop without one (GNOME without its extension) must not
    /// make the window vanish without a way back.
    /// </summary>
    public bool IsVisible => !disposed && DesktopBus.HasTray();

    public void SetMenu(IReadOnlyList<TrayMenuItem> items)
    {
        var menu = new NativeMenu();
        foreach (var item in items)
        {
            var entry = new NativeMenuItem(item.Text) { ToggleType = item.Checked ? MenuItemToggleType.CheckBox : MenuItemToggleType.None, IsChecked = item.Checked };
            entry.Click += (_, _) => item.Click();
            menu.Items.Add(entry);
        }
        icon.Menu = menu;
    }

    public void SetState(bool newNotes, bool working, string tooltip)
    {
        if (disposed) return;
        if (icon.ToolTipText != tooltip) icon.ToolTipText = tooltip;
        if (badgeOn == newNotes && this.working == working) return;
        if (badgeOn != newNotes) Log.Info("Tray badge " + (newNotes ? "on" : "off"));
        if (this.working != working)
        {
            Log.Info("Tray activity " + (working ? "on" : "off"));
            // New work while the fade still runs out goes on from the step that is shown; only a feather at rest starts anew.
            if (working && !pulse.IsEnabled) { level = 0; fadeShift = TimeSpan.Zero; fade.Restart(); pulse.Start(); }
            // The end of the work, whatever ended it, never cuts the fade off: it goes back to the plain feather step by step.
            if (!working)
            {
                var rounds = FadeTime / FadePeriod;
                var phase = rounds - Math.Floor(rounds);
                fadeShift += FadePeriod * (TurnBack(phase) - phase);
                fadeEnd = FadePeriod * Math.Ceiling(Math.Max(FadeTime / FadePeriod, 0.001));
            }
        }
        badgeOn = newNotes; this.working = working;
        ShowIcon();
    }

    /// <summary>
    /// Where the fade goes on when the work ends at this point of a round (0..1: plain, gold at 0.5, plain again). On the way
    /// to gold it turns back from the same shade instead of first going all the way up; right at the start it runs its round,
    /// so work of a moment (one clicked edit) still shows one whole fade.
    /// </summary>
    internal static double TurnBack(double phase) => phase is >= 0.25 and < 0.5 ? 1 - phase : phase;

    void FadeTick()
    {
        var t = FadeTime;
        if (!working && t >= fadeEnd) { pulse.Stop(); fade.Reset(); fadeShift = TimeSpan.Zero; level = 0; ShowIcon(); return; }
        // A cosine: slow at both ends, so the turn at full gold and at the plain feather is soft.
        var next = (int)Math.Round(GoldSteps * (0.5 - 0.5 * Math.Cos(2 * Math.PI * (t / FadePeriod))));
        if (next == level) return;   // nothing new to show: the tray is left alone
        level = next;
        ShowIcon();
    }

    void ShowIcon() => icon.Icon = Picture(pulse.IsEnabled ? level : 0, badgeOn);

    WindowIcon Picture(int gold, bool dot)
    {
        if (made.TryGetValue((gold, dot), out var done)) return done;
        using var bitmap = Draw((double)gold / GoldSteps, dot, panelLight, Size);
        using var png = new MemoryStream();
        bitmap.Save(png, PngBitmapEncoderOptions.Default);
        png.Position = 0;
        return made[(gold, dot)] = new WindowIcon(png);
    }

    public void ShowHint(string title, string text) => DesktopBus.Notify(title, text);

    void RefreshTheme()
    {
        if (Theme.PanelIsLight == panelLight) return;
        panelLight = Theme.PanelIsLight;
        made.Clear();
        ShowIcon();
    }

    public void Dispose()
    {
        disposed = true;
        pulse.Stop();
        Theme.Changed -= RefreshTheme;
        icons.Clear();
        icon.Dispose();
    }

    /// <summary>
    /// The feather for a light or a dark panel, blended towards gold (0 = as it is, 1 = gold; "recordings are processed") and, if
    /// wanted, with a small green dot in its lower right corner ("new notes").
    /// </summary>
    internal static RenderTargetBitmap Draw(double gold, bool dot, bool panelLight, int size)
    {
        using var file = AssetLoader.Open(new Uri($"avares://Jotter/Assets/{(panelLight ? "TrayLight" : "TrayDark")}.ico"));
        using var feather = new Bitmap(LargestPicture(file));
        var target = new RenderTargetBitmap(new PixelSize(size, size));
        using var dc = target.CreateDrawingContext();
        var all = new Rect(0, 0, size, size);
        using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
        {
            dc.DrawImage(feather, all);
            if (gold > 0)
                // A darker gold on a light panel, where the bright one is too pale.
                using (dc.PushOpacityMask(new ImageBrush(feather), all))
                    dc.FillRectangle(new SolidColorBrush(panelLight ? Color.FromRgb(200, 140, 30) : Color.FromRgb(224, 176, 80), gold), all);
        }
        if (dot)
        {
            double d = Math.Max(6, size * 5 / 11) - 1;
            var r = new Rect(size - d - 1, size - d - 1, d, d);
            dc.DrawEllipse(Brushes.White, null, r.Inflate(1));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(34, 197, 94)), null, r);
        }
        return target;
    }

    /// <summary>The largest picture in an icon file, as a file of its own.</summary>
    static MemoryStream LargestPicture(Stream ico)
    {
        using var all = new MemoryStream();
        ico.CopyTo(all);
        var bytes = all.ToArray();
        int count = BitConverter.ToUInt16(bytes, 4), best = 6, width = 0;
        for (var i = 0; i < count; i++)
        {
            int at = 6 + 16 * i, w = bytes[at] == 0 ? 256 : bytes[at];
            if (w > width) (best, width) = (at, w);
        }
        int length = BitConverter.ToInt32(bytes, best + 8), offset = BitConverter.ToInt32(bytes, best + 12);
        // An icon with this one picture: Skia reads it whether the picture is a PNG or not.
        var one = new MemoryStream();
        using (var w = new BinaryWriter(one, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)1);
            w.Write(bytes, best, 12);
            w.Write(22);
            w.Write(bytes, offset, length);
        }
        one.Position = 0;
        return one;
    }
}
