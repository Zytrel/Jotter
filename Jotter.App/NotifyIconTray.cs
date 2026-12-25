using System.IO;
using System.Windows;
using Jotter.Core;
using Forms = System.Windows.Forms;

namespace Jotter.App;

/// <summary>Windows Forms NotifyIcon: the most dependable tray icon; the icons are the ones embedded in the app and follow the theme.</summary>
public sealed class NotifyIconTray : ITray
{
    readonly Forms.NotifyIcon icon;
    System.Drawing.Icon plain = null!;
    System.Drawing.Icon? badge;
    // The feather on its way to gold and back, shown one after the other while recordings are processed. Made when first
    // needed, one set without and one with the "new notes" dot.
    System.Drawing.Icon[]? goldPlain, goldBadge;
    const int GoldSteps = 16;
    static readonly TimeSpan FadePeriod = TimeSpan.FromMilliseconds(2400);   // to gold and back
    readonly System.Windows.Threading.DispatcherTimer pulse;   // runs only while the feather fades
    // The fade follows the clock, not the number of ticks: a tick that comes late (busy UI thread) skips ahead instead of
    // stretching the fade, which looked jerky.
    readonly System.Diagnostics.Stopwatch fade = new();
    TimeSpan fadeShift;   // added to the stopwatch: lets the fade turn back early without a jump
    TimeSpan FadeTime => fade.Elapsed + fadeShift;
    TimeSpan fadeEnd;   // work is over: the fade runs on to here (its next return to the plain feather) and stops
    int level;          // the step towards gold that is shown, 0 = plain
    bool taskbarLight, badgeOn, working, disposed;

    public event Action? Activated;

    public NotifyIconTray()
    {
        BuildIcons();
        Theme.Changed += RefreshTheme;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;   // the taskbar colour changes independently of the app theme
        icon = new Forms.NotifyIcon { Icon = plain, Text = "Jotter", Visible = true };
        pulse = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(40) };
        pulse.Tick += (_, _) => FadeTick();
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Activated?.Invoke(); };   // single left click opens; right click keeps the menu
        Log.Info($"Tray icon created ({plain.Width}x{plain.Height})");
    }

    public bool IsVisible => icon.Visible;

    public void SetMenu(IReadOnlyList<TrayMenuItem> items)
    {
        var menu = new Forms.ContextMenuStrip();
        foreach (var item in items) menu.Items.Add(new Forms.ToolStripMenuItem(item.Text, null, (_, _) => item.Click()) { Checked = item.Checked });
        icon.ContextMenuStrip?.Dispose();
        icon.ContextMenuStrip = menu;
        icon.Visible = true;
    }

    public void SetState(bool newNotes, bool working, string tooltip)
    {
        if (disposed) return;
        if (icon.Text != tooltip) icon.Text = tooltip;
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

    /// <summary>Puts the icon of the current state into the tray: plain or with the dot, and while working the current step towards gold.</summary>
    void ShowIcon()
    {
        var still = badgeOn && badge != null ? badge : plain;
        if (level == 0 || !pulse.IsEnabled) { icon.Icon = still; return; }
        try
        {
            ref var frames = ref badgeOn ? ref goldBadge : ref goldPlain;
            frames ??= Enumerable.Range(1, GoldSteps).Select(i => MakeIcon(plain, (double)i / GoldSteps, badgeOn, taskbarLight)).ToArray();
            icon.Icon = frames[level - 1];
        }
        catch (Exception ex)
        {
            // Without the gold icons the tray keeps its usual one; no new attempt with every tick.
            Log.Error("Tray activity icons could not be created", ex);
            pulse.Stop(); fade.Reset(); fadeShift = TimeSpan.Zero; level = 0; icon.Icon = still;
        }
    }

    // ToolTipIcon.None: the Info icon is a blue "i"; the notification then shows the (gray) app icon only.
    public void ShowHint(string title, string text) => icon.ShowBalloonTip(3000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        disposed = true;
        pulse.Stop();
        Theme.Changed -= RefreshTheme;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        icon.Dispose();
        badge?.Dispose();
        DisposeGold();
        if (plain != System.Drawing.SystemIcons.Application) plain.Dispose();
    }

    /// <summary>Loads the tray icon of the current theme and makes its "new notes" variant.</summary>
    void BuildIcons()
    {
        taskbarLight = Theme.TaskbarIsLight;
        try
        {
            plain = LoadPlain(taskbarLight, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception ex) { Log.Error("Tray icon resource missing, using the default icon", ex); plain = System.Drawing.SystemIcons.Application; }
        badge = null;
        try { badge = MakeIcon(plain, 0, true, taskbarLight); } catch (Exception ex) { Log.Error("Tray badge icon could not be created", ex); }
    }

    void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) => Application.Current?.Dispatcher.BeginInvoke(RefreshTheme);

    void RefreshTheme()
    {
        if (Theme.TaskbarIsLight == taskbarLight) return;
        var (oldPlain, oldBadge, oldGold) = (plain, badge, (goldPlain ?? []).Concat(goldBadge ?? []).ToArray());
        goldPlain = goldBadge = null;
        BuildIcons();
        ShowIcon();
        // The icons of the other theme hold GDI handles: release them once the tray shows the new ones.
        foreach (var i in oldGold) i.Dispose();
        oldBadge?.Dispose();
        if (oldPlain != System.Drawing.SystemIcons.Application) oldPlain.Dispose();
    }

    /// <summary>The tray icon as it is built into the app, for a light or a dark taskbar, in the size closest to the wanted one.</summary>
    internal static System.Drawing.Icon LoadPlain(bool taskbarLight, System.Drawing.Size size)
    {
        using var s = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/{(taskbarLight ? "TrayLight" : "TrayDark")}.ico"))!.Stream;
        return new System.Drawing.Icon(s, size);
    }

    internal const int FadeSteps = GoldSteps;

    void DisposeGold()
    {
        foreach (var i in (goldPlain ?? []).Concat(goldBadge ?? [])) i.Dispose();
        goldPlain = goldBadge = null;
    }

    /// <summary>
    /// A variant of the tray icon: the feather blended towards gold (0 = as it is, 1 = gold; "recordings are processed") and,
    /// if wanted, a small green dot in its lower right corner ("new notes").
    /// </summary>
    internal static System.Drawing.Icon MakeIcon(System.Drawing.Icon plain, double gold, bool dot, bool taskbarLight, System.Drawing.Size? iconSize = null)
    {
        var size = iconSize ?? Forms.SystemInformation.SmallIconSize;
        using var small = new System.Drawing.Icon(plain, size);
        using var bmp = small.ToBitmap();
        if (gold > 0)
        {
            // A darker gold on a light taskbar, where the bright one is too pale.
            var (gr, gg, gb) = taskbarLight ? (200, 140, 30) : (224, 176, 80);
            for (var y = 0; y < bmp.Height; y++)
                for (var x = 0; x < bmp.Width; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    if (c.A == 0) continue;
                    bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(c.A, Mix(c.R, gr), Mix(c.G, gg), Mix(c.B, gb)));
                }
            int Mix(int from, int to) => (int)Math.Round(from + (to - from) * gold);
        }
        if (dot)
        {
            using var g = System.Drawing.Graphics.FromImage(bmp);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var d = Math.Max(6, size.Width * 5 / 11);
            var r = new System.Drawing.Rectangle(size.Width - d, size.Height - d, d - 1, d - 1);
            using var ring = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            using var fill = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(34, 197, 94));
            g.FillEllipse(ring, r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2);
            g.FillEllipse(fill, r);
        }
        return ToIcon(bmp);
    }

    /// <summary>
    /// An icon with exactly the pixels of the bitmap. Bitmap.GetHicon is not used for it: it darkens every half-transparent
    /// pixel (the soft edge of the feather), so the icons made here were dimmer than the plain one, and the plain one flashed
    /// up in the fade.
    /// </summary>
    static System.Drawing.Icon ToIcon(System.Drawing.Bitmap bmp)
    {
        using var png = new MemoryStream();
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        using var ico = new MemoryStream();
        using (var w = new BinaryWriter(ico, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)1);                 // icon file with one picture
            w.Write((byte)bmp.Width); w.Write((byte)bmp.Height); w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);                                    // planes, bits per pixel
            w.Write((int)png.Length); w.Write(22);                                    // size and place of the picture (a PNG)
            w.Write(png.ToArray());
        }
        ico.Position = 0;
        return new System.Drawing.Icon(ico, bmp.Size);
    }
}
