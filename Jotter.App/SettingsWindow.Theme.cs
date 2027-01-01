using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The choice of the theme: a small picture of each, and for "Custom" its three colors with a preview. As everything in the
/// settings it takes effect with OK; until then the preview shows what the colors look like.
/// </summary>
public partial class SettingsWindow
{
    readonly Dictionary<string, RadioButton> themeTiles = [];
    readonly StackPanel customColors = new() { Margin = new Thickness(0, 10, 0, 0) };
    readonly Border colorsPreview = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(14, 8, 12, 8), Margin = new Thickness(0, 10, 0, 8) };
    string pickedTheme = AppTheme.Dark;
    AppColors pickedColors = new();

    StackPanel ThemeChoice()
    {
        (pickedTheme, pickedColors) = (Result.Theme, Result.Colors);
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-4, 6, -4, 0) };
        foreach (var (code, label) in SettingsForm.Themes)
        {
            var tile = new RadioButton { GroupName = "Theme", Uid = code, Tag = label, Content = new ThemePicture(code, pickedColors), IsChecked = code == pickedTheme, Margin = new Thickness(4, 4, 4, 6) };
            tile.SetResourceReference(StyleProperty, "ThemeTile");
            AutomationProperties.SetName(tile, label);
            tile.Checked += (_, _) => ChooseTheme(code);
            themeTiles[code] = tile;
            tiles.Children.Add(tile);
        }
        customColors.Children.Add(ColorRow("PrimaryColor", c => c.Primary, (c, v) => c with { Primary = v }));
        customColors.Children.Add(ColorRow("SecondaryColor", c => c.Secondary, (c, v) => c with { Secondary = v }));
        customColors.Children.Add(ColorRow("BackgroundColor", c => c.Page, (c, v) => c with { Background = v }));
        colorsPreview.Child = PreviewContent();
        customColors.Children.Add(colorsPreview);
        customColors.Children.Add(new TextBlock { Text = Strings.Get("ThemeCustomNote"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = SettingsLayout.Res("Muted") });
        ShowColors();
        return new StackPanel { Children = { new TextBlock { Text = Strings.Get("Theme") }, tiles, customColors } };
    }

    void ChooseTheme(string theme)
    {
        if (theme == pickedTheme) return;
        // "Custom" starts with what was chosen before; colors that were picked are only replaced after a question.
        if (theme == AppTheme.Custom)
        {
            var replace = true;
            if (AppTheme.Picked(pickedColors))
            {
                var ask = new ConfirmWindow(Strings.Get("ReplaceColors"), Strings.Get("ReplaceColorsText", SettingsForm.ThemeName(pickedTheme)),
                    Strings.Get("ReplaceColorsYes"), Strings.Get("Cancel"), remember: false, other: Strings.Get("ReplaceColorsNo")).OwnedBy(this);
                if (ask.ShowDialog() != true) { themeTiles[pickedTheme].IsChecked = true; return; }
                replace = !ask.Other;
            }
            if (replace) pickedColors = AppTheme.CustomStart(pickedTheme, new AppColors(), Theme.SystemIsDark);
        }
        pickedTheme = theme;
        ShowColors();
    }

    readonly List<Action> colorRows = [];

    /// <summary>The picked colors on their rows, in the preview and in the picture of "Custom".</summary>
    void ShowColors()
    {
        customColors.Visibility = pickedTheme == AppTheme.Custom ? Visibility.Visible : Visibility.Collapsed;
        foreach (var row in colorRows) row();
        ShowPreview();
    }

    void ShowPreview()
    {
        ((ThemePicture)themeTiles[AppTheme.Custom].Content).Show(pickedColors);
        // The preview has the brushes of its theme in itself, so everything in it finds those and not the ones of the window.
        var brushes = new ResourceDictionary();
        foreach (var dict in Theme.Dictionaries(AppTheme.Custom, pickedColors)) brushes.MergedDictionaries.Add(dict);
        colorsPreview.Resources = brushes;
    }

    /// <summary>One of the colors; a click opens its picker below it and closes that of another one.</summary>
    StackPanel ColorRow(string name, Func<AppColors, int> get, Func<AppColors, int, AppColors> set)
    {
        var picker = new ColorPicker(get(pickedColors), SettingsForm.QuickColors) { Visibility = Visibility.Collapsed };
        var dot = new Ellipse { Width = 24, Height = 24, StrokeThickness = 1.5, Margin = new Thickness(12, 0, 0, 0), Stroke = SettingsLayout.Res("Muted") };
        var arrow = new DropDownArrow { Width = 8.5, Height = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 2, 0), Stroke = SettingsLayout.Res("Muted") };
        var head = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(arrow, Dock.Right); DockPanel.SetDock(dot, Dock.Right);
        head.Children.Add(arrow); head.Children.Add(dot);
        head.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = Strings.Get(name) },
                new TextBlock { Text = Strings.Get(name + "Note"), FontSize = 12, Margin = new Thickness(0, 1, 0, 0), Foreground = SettingsLayout.Res("Muted") }
            }
        });
        var button = new ToggleButton { Content = head, Uid = name };
        button.SetResourceReference(StyleProperty, "RowToggle");
        AutomationProperties.SetName(button, Strings.Get(name));
        button.Checked += (_, _) =>
        {
            foreach (var other in customColors.Children.OfType<StackPanel>().Select(r => (ToggleButton)r.Children[0])) if (other != button) other.IsChecked = false;
            (picker.Visibility, arrow.IsOpen) = (Visibility.Visible, true);
        };
        button.Unchecked += (_, _) => (picker.Visibility, arrow.IsOpen) = (Visibility.Collapsed, false);
        picker.Picked += color =>
        {
            pickedColors = set(pickedColors, color);
            ShowDot();
            ShowPreview();
        };
        colorRows.Add(() => { picker.Show(get(pickedColors)); ShowDot(); });
        return new StackPanel { Children = { button, picker } };

        void ShowDot() => dot.Fill = new SolidColorBrush(Theme.Argb(get(pickedColors)));
    }

    /// <summary>Something like a few spoken words.</summary>
    static readonly float[] SamplePeaks = Enumerable.Range(0, 96).Select(i => (float)(0.12 + 0.75 * Math.Pow(Math.Sin(i * Math.PI / 9), 2) * (0.65 + 0.35 * Math.Sin(i * 1.7)))).ToArray();

    /// <summary>A new, starred note, its waveform and the record button. Nothing here does anything.</summary>
    DockPanel PreviewContent()
    {
        colorsPreview.SetResourceReference(Border.BackgroundProperty, "Bg");
        colorsPreview.SetResourceReference(Border.BorderBrushProperty, "Line");

        var unread = Painted(new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }, "Secondary");
        var disc = Painted(new Rectangle { Width = 44, Height = 44, RadiusX = Theme.IsModern ? 13 : 22, RadiusY = Theme.IsModern ? 13 : 22 }, "PrimaryFill");
        var mic = Painted(new Path { Width = 14, Height = 18, Stretch = Stretch.Uniform, Data = MainWindow.MicShape }, "OnPrimaryFill");
        var record = new Grid { Margin = new Thickness(12, 0, 0, 0), Children = { disc, mic } };
        var speed = new TextBlock { Text = "1x", FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        speed.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryText");
        var title = new TextBlock { Text = Strings.Get("ColorPreview"), FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var star = Painted(new Path { Width = 14, Height = 13, Stretch = Stretch.Uniform, Margin = new Thickness(8, 0, 0, 0), Data = Geometry.Parse("M12,2 L15.09,8.63 L22,9.24 L16.54,13.97 L18.18,21 L12,17.27 L5.82,21 L7.46,13.97 L2,9.24 L9.19,8.63 Z") }, "Secondary");
        var wave = new WaveformView { Height = 28, Margin = new Thickness(0, 4, 0, 0), Peaks = SamplePeaks, Progress = 0.55, IsHitTestVisible = false };
        foreach (var (property, brush) in new[] { (WaveformView.BarBrushProperty, "Wave"), (WaveformView.LoudBrushProperty, "WaveLoud"), (WaveformView.PlayedQuietBrushProperty, "SecondaryQuiet"), (WaveformView.PlayedBrushProperty, "Secondary") })
            wave.SetResourceReference(property, brush);

        DockPanel.SetDock(unread, Dock.Left); DockPanel.SetDock(record, Dock.Right); DockPanel.SetDock(speed, Dock.Right);
        var content = new DockPanel { Children = { unread, record, speed, new StackPanel { Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { title, star } }, wave } } } };
        return content;

        static T Painted<T>(T shape, string brush) where T : Shape { shape.SetResourceReference(Shape.FillProperty, brush); return shape; }
    }
}
