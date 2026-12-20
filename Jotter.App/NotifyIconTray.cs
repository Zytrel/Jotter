using System.Runtime.InteropServices;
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
    bool taskbarLight, badgeOn;

    public event Action? Activated;

    public NotifyIconTray()
    {
        BuildIcons();
        Theme.Changed += RefreshTheme;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;   // the taskbar colour changes independently of the app theme
        icon = new Forms.NotifyIcon { Icon = plain, Text = "Jotter", Visible = true };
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

    public void SetBadge(bool on, string tooltip)
    {
        if (badgeOn == on || (on && badge == null)) return;
        badgeOn = on;
        icon.Icon = on ? badge : plain;
        icon.Text = tooltip;
        Log.Info("Tray badge " + (on ? "on" : "off"));
    }

    // ToolTipIcon.None: the Info icon is a blue "i"; the notification then shows the (gray) app icon only.
    public void ShowHint(string title, string text) => icon.ShowBalloonTip(3000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        Theme.Changed -= RefreshTheme;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        icon.Dispose();
        badge?.Dispose();
        if (plain != System.Drawing.SystemIcons.Application) plain.Dispose();
    }

    /// <summary>Loads the tray icon of the current theme and makes its "new notes" variant.</summary>
    void BuildIcons()
    {
        taskbarLight = Theme.TaskbarIsLight;
        try
        {
            using var s = Application.GetResourceStream(Theme.TrayIconUri)!.Stream;
            plain = new System.Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception ex) { Log.Error("Tray icon resource missing, using the default icon", ex); plain = System.Drawing.SystemIcons.Application; }
        badge = null;
        try { badge = MakeBadgedIcon(plain); } catch (Exception ex) { Log.Error("Tray badge icon could not be created", ex); }
    }

    void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) => Application.Current?.Dispatcher.BeginInvoke(RefreshTheme);

    void RefreshTheme()
    {
        if (Theme.TaskbarIsLight == taskbarLight) return;
        var (oldPlain, oldBadge) = (plain, badge);
        BuildIcons();
        icon.Icon = badgeOn && badge != null ? badge : plain;
        // The icons of the other theme hold GDI handles: release them once the tray shows the new ones.
        oldBadge?.Dispose();
        if (oldPlain != System.Drawing.SystemIcons.Application) oldPlain.Dispose();
    }

    /// <summary>The tray icon with a small green dot in its lower right corner ("new notes").</summary>
    static System.Drawing.Icon MakeBadgedIcon(System.Drawing.Icon plain)
    {
        var size = Forms.SystemInformation.SmallIconSize;
        using var small = new System.Drawing.Icon(plain, size);
        using var bmp = small.ToBitmap();
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var d = Math.Max(6, size.Width * 5 / 11);
            var r = new System.Drawing.Rectangle(size.Width - d, size.Height - d, d - 1, d - 1);
            using var ring = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            using var dot = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(34, 197, 94));
            g.FillEllipse(ring, r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2);
            g.FillEllipse(dot, r);
        }
        var h = bmp.GetHicon();
        try { using var tmp = System.Drawing.Icon.FromHandle(h); return (System.Drawing.Icon)tmp.Clone(); }
        finally { DestroyIcon(h); }
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
}
