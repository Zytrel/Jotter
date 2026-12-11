using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

public enum UpdateChoice { Later, OpenPage, Install }

/// <summary>Popup for a new version: release page, update now (when possible) or later, with "Don't show again".</summary>
public sealed class UpdateWindow : Window
{
    public UpdateChoice Choice { get; private set; } = UpdateChoice.Later;
    public bool DontShowAgain => dontShow.IsChecked == true;
    readonly CheckBox dontShow = new() { Content = Strings.Get("UpdateDontShow"), Margin = new Thickness(0, 14, 0, 0) };

    public UpdateWindow(UpdateInfo update, bool canInstall, string? note)
    {
        Title = Strings.Get("UpdatePopupTitle");
        Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        panel.Children.Add(new TextBlock { Text = Strings.Get("UpdatePopupText", update.Version, VersionInfo.Current), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        if (!string.IsNullOrEmpty(note))
        {
            var n = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
            n.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            panel.Children.Add(n);
        }
        dontShow.SetResourceReference(ForegroundProperty, "Text");
        panel.Children.Add(dontShow);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button Make(string text, UpdateChoice choice, bool def = false, bool cancel = false)
        {
            var b = new Button { Content = text, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), IsDefault = def, IsCancel = cancel };
            b.Click += (_, _) => { Choice = choice; DialogResult = choice != UpdateChoice.Later; };
            return b;
        }
        if (canInstall) buttons.Children.Add(Make(Strings.Get("UpdateNow"), UpdateChoice.Install, def: true));
        buttons.Children.Add(Make(Strings.Get("UpdateOpenPage"), UpdateChoice.OpenPage, def: !canInstall));
        buttons.Children.Add(Make(Strings.Get("UpdateLater"), UpdateChoice.Later, cancel: true));
        panel.Children.Add(buttons);
        Content = panel;
    }
}
