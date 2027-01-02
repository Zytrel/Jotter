using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Jotter.App;

/// <summary>
/// A dialog with the manners of a WPF window, so that the dialogs of both apps read alike: setting <see cref="DialogResult"/>
/// closes it, and so does a button with IsCancel (also with Esc). <see cref="ShowAsync"/> ends when it is closed.
/// </summary>
public class Dialog : Window
{
    /// <summary>The frame Windows draws around a window counts in its width there, here it does not.</summary>
    const double Frame = 16;

    bool? result;
    bool closing;

    /// <summary>True: confirmed. Setting it closes the dialog.</summary>
    public bool? DialogResult { get => result; set { result = value; if (!closing && IsVisible) Close(); } }

    protected override Type StyleKeyOverride => typeof(Window);

    /// <param name="width">As it is given on Windows, with the frame.</param>
    protected Dialog(double width, double fontSize = 12)
    {
        Width = width - Frame;
        SizeToContent = SizeToContent.Height;
        CanResize = false; CanMinimize = false; CanMaximize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontSize = fontSize;
        this.Follow(FontFamilyProperty, "Sans").Follow(BackgroundProperty, "Panel").Follow(ForegroundProperty, "Text");
        AddHandler(Button.ClickEvent, (_, e) => { if (!closing && e.Source is Button { IsCancel: true }) DialogResult = false; }, RoutingStrategies.Bubble, handledEventsToo: true);
        Closing += (_, e) => closing = true;
        Opened += (_, _) => Activate();   // some window managers leave the keyboard with the owner
        // Esc closes it also without a button for that, unless a dropdown or a text box needs the key first.
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; DialogResult = false; } };
    }

    /// <summary>
    /// Shows the dialog over its owner and waits until it is closed. True: confirmed. An owner that is closed, hidden in the
    /// tray or never was shown cannot have one: the dialog stands alone in the middle of the screen then.
    /// </summary>
    public async Task<bool> ShowAsync(Window? owner)
    {
        if (owner is { IsVisible: true, PlatformImpl: not null })
        {
            // At the first start the window is so new that the desktop has not said yet where it put it.
            var shown = Environment.TickCount64;
            void Centre(object? o, PixelPointEventArgs e)
            {
                if (Environment.TickCount64 - shown > 1000) return;
                var (outer, inner) = (owner.FrameSize ?? owner.ClientSize, FrameSize ?? ClientSize);
                Position = e.Point + PixelPoint.FromPoint(new Point((outer.Width - inner.Width) / 2, (outer.Height - inner.Height) / 2), owner.DesktopScaling);
            }
            owner.PositionChanged += Centre;
            try { await ShowDialog(owner); }
            finally { owner.PositionChanged -= Centre; }
            return result == true;
        }
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        var closed = new TaskCompletionSource();
        Closed += (_, _) => closed.TrySetResult();
        Show();
        await closed.Task;
        return result == true;
    }

    /// <summary>The window a control of a dialog stands in, for the next dialog over it.</summary>
    public static Window? Of(Control control) => GetTopLevel(control) as Window;
}
