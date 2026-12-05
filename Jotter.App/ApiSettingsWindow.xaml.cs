using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// API backends. Two task sections (transcription, titles/corrections) choose a provider; below, one block per provider holds
/// endpoint, models and key. Every label has a tooltip. Works on a copy until OK is pressed.
/// </summary>
public partial class ApiSettingsWindow : Window
{
    public ApiSettings Result { get; }
    readonly ApiSettings original;

    // Controls of one provider block, read back on OK.
    sealed record Block(ProviderInfo Info, Expander Expander, TextBox Endpoint, TextBox? TModel, TextBox? XModel, PasswordBox Key, TextBlock KeyState);
    readonly List<Block> blocks = [];
    CheckBox tEnabled = null!, xEnabled = null!;
    ComboBox tProvider = null!, xProvider = null!;

    public ApiSettingsWindow(ApiSettings current)
    {
        InitializeComponent();
        original = current;
        Result = current.Clone();
        Title = Strings.Get("ApiSettings");
        OkBtn.Content = Strings.Get("Ok");
        CancelBtn.Content = Strings.Get("Cancel");
        Build();
    }

    static System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)Application.Current.FindResource(key);

    /// <summary>Small circled "?" that explains the property next to it when the mouse hovers over it.</summary>
    static Border HelpIcon(string tip)
    {
        var tb = new TextBlock { Text = "?", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Res("Muted"),
            Background = System.Windows.Media.Brushes.Transparent, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Help, Child = tb, ToolTip = Tip(tip)
        };
        ToolTipService.SetInitialShowDelay(icon, 100);
        ToolTipService.SetShowDuration(icon, 40000);
        icon.MouseEnter += (_, _) => { icon.BorderBrush = Res("Accent"); tb.Foreground = Res("Accent"); };
        icon.MouseLeave += (_, _) => { icon.BorderBrush = Res("Muted"); tb.Foreground = Res("Muted"); };
        return icon;
    }

    /// <summary>Tooltips wrap at a sensible width.</summary>
    static ToolTip Tip(string text) => new() { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 } };

    /// <summary>Property label followed by its "?" icon.</summary>
    static StackPanel Label(string text, string tip, Thickness? margin = null) => new()
    {
        Orientation = Orientation.Horizontal, Margin = margin ?? new Thickness(0, 8, 0, 2),
        Children = { new TextBlock { Text = text, Foreground = Res("Muted") }, HelpIcon(tip) }
    };

    static StackPanel Header(string text, string tip) => new()
    {
        Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 6),
        Children = { new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 15 }, HelpIcon(tip) }
    };

    void Build()
    {
        ToolTipService.SetShowDuration(Root, 40000);
        ToolTipService.SetInitialShowDelay(Root, 150);

        Root.Children.Add(new TextBlock { Text = Strings.Get("ApiNotice"), TextWrapping = TextWrapping.Wrap, Foreground = (System.Windows.Media.Brush)FindResource("Danger") });

        // Section 1: transcription
        Root.Children.Add(Header(Strings.Get("ApiSecTranscribe"), Strings.Get("Tip.Transcribe")));
        (tEnabled, tProvider) = TaskRow(Strings.Get("ApiTranscribe"), Strings.Get("Tip.Transcribe"), Result.TranscribeEnabled, Result.TranscribeProvider, p => p.Transcribes);

        // Section 2: titles and corrections
        Root.Children.Add(Header(Strings.Get("ApiSecText"), Strings.Get("Tip.Text")));
        (xEnabled, xProvider) = TaskRow(Strings.Get("ApiText"), Strings.Get("Tip.Text"), Result.TextEnabled, Result.TextProvider, p => p.Texts);

        // Section 3: one block per provider
        Root.Children.Add(Header(Strings.Get("ApiSecProviders"), Strings.Get("Tip.Providers")));
        foreach (var info in ApiProviders.All) Root.Children.Add(BuildBlock(info).Expander);

        Root.Children.Add(new TextBlock { Text = Strings.Get("ApiFallbackNote"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 14, 0, 8), Foreground = (System.Windows.Media.Brush)FindResource("Muted") });

        tProvider.SelectionChanged += (_, _) => Expand(tProvider);
        xProvider.SelectionChanged += (_, _) => Expand(xProvider);
        Expand(tProvider); Expand(xProvider);
    }

    (CheckBox, ComboBox) TaskRow(string text, string tip, bool enabled, string selected, Func<ProviderInfo, bool> filter)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var combo = new ComboBox { Width = 230, Padding = new Thickness(6, 4, 6, 4) };
        var comboHelp = HelpIcon(Strings.Get("Tip.ProviderChoice"));
        DockPanel.SetDock(combo, Dock.Right); DockPanel.SetDock(comboHelp, Dock.Right);
        foreach (var p in ApiProviders.All.Where(filter))
        {
            var item = new ComboBoxItem { Content = p.Name, Tag = p.Id, ToolTip = Tip(Strings.Get("ProvTip." + p.Id)) };
            combo.Items.Add(item);
            if (p.Id == selected) combo.SelectedItem = item;
        }
        if (combo.SelectedItem == null) combo.SelectedIndex = 0;
        var check = new CheckBox { Content = text, IsChecked = enabled, Foreground = Res("Text"), VerticalAlignment = VerticalAlignment.Center };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { check, HelpIcon(tip) } };
        panel.Children.Add(comboHelp); panel.Children.Add(combo); panel.Children.Add(left);
        Root.Children.Add(panel);
        return (check, combo);
    }

    /// <summary>Opens the blocks of the selected providers so that the user finds endpoint, model and key right away.</summary>
    void Expand(ComboBox box)
    {
        if (box.SelectedItem is ComboBoxItem { Tag: string id })
            blocks.First(b => b.Info.Id == id).Expander.IsExpanded = true;
    }

    Block BuildBlock(ProviderInfo info)
    {
        var cfg = Result.For(info.Id);
        var grid = new StackPanel { Margin = new Thickness(16, 2, 4, 10) };
        var endpoint = new TextBox { Text = cfg.Endpoint.Length > 0 ? cfg.Endpoint : info.DefaultUrl, Padding = new Thickness(6, 4, 6, 4) };
        grid.Children.Add(Label(Strings.Get("ApiEndpoint"), Strings.Get("Tip.Endpoint")));
        grid.Children.Add(endpoint);

        TextBox? tModel = null, xModel = null;
        if (info.Transcribes)
        {
            tModel = new TextBox { Text = cfg.TranscribeModel.Length > 0 ? cfg.TranscribeModel : info.TranscribeModel, Padding = new Thickness(6, 4, 6, 4) };
            grid.Children.Add(Label(Strings.Get("ApiModelTranscribe"), Strings.Get("Tip.ModelT")));
            grid.Children.Add(tModel);
        }
        if (info.Texts)
        {
            xModel = new TextBox { Text = cfg.TextModel.Length > 0 ? cfg.TextModel : info.TextModel, Padding = new Thickness(6, 4, 6, 4) };
            grid.Children.Add(Label(Strings.Get("ApiModelText"), Strings.Get("Tip.ModelX")));
            grid.Children.Add(xModel);
        }

        var state = new TextBlock { Foreground = Res("Muted") };
        var stateRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 2), Children = { state, HelpIcon(Strings.Get("Tip.Key")) } };
        void RefreshState() => state.Text = Strings.Get("ApiKey") + " " + (cfg.KeyProtected.Length > 0 ? Strings.Get("ApiKeySaved") : Strings.Get("ApiKeyNone"));
        RefreshState();
        var key = new PasswordBox { Padding = new Thickness(6, 4, 6, 4), ToolTip = Tip(Strings.Get("Tip.Key")) };
        var remove = new Button { Content = Strings.Get("ApiRemoveKey"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        remove.Click += (_, _) => { cfg.KeyProtected = ""; key.Clear(); RefreshState(); };
        var keyRow = new DockPanel();
        DockPanel.SetDock(remove, Dock.Right);
        keyRow.Children.Add(remove); keyRow.Children.Add(key);
        grid.Children.Add(stateRow); grid.Children.Add(keyRow);

        var abilities = (info.Transcribes ? Strings.Get("AbilityTranscribe") : "") + (info.Transcribes && info.Texts ? " + " : "") + (info.Texts ? Strings.Get("AbilityText") : "");
        var exp = new Expander
        {
            Header = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new TextBlock { Text = $"{info.Name}   ·   {abilities}", FontWeight = FontWeights.SemiBold, Foreground = Res("Text") }, HelpIcon(Strings.Get("ProvTip." + info.Id)) }
            },
            Content = grid, Margin = new Thickness(0, 2, 0, 2), Foreground = (System.Windows.Media.Brush)FindResource("Text")
        };
        var b = new Block(info, exp, endpoint, tModel, xModel, key, state);
        blocks.Add(b);
        return b;
    }

    static string Pick(ComboBox c) => (string)((ComboBoxItem)c.SelectedItem).Tag;

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result.TranscribeEnabled = tEnabled.IsChecked == true;
        Result.TranscribeProvider = Pick(tProvider);
        Result.TextEnabled = xEnabled.IsChecked == true;
        Result.TextProvider = Pick(xProvider);

        foreach (var b in blocks)
        {
            var c = Result.For(b.Info.Id);
            // Values equal to the default are stored as "" so that later default updates apply.
            c.Endpoint = b.Endpoint.Text.Trim() == b.Info.DefaultUrl ? "" : b.Endpoint.Text.Trim();
            if (b.TModel != null) c.TranscribeModel = b.TModel.Text.Trim() == b.Info.TranscribeModel ? "" : b.TModel.Text.Trim();
            if (b.XModel != null) c.TextModel = b.XModel.Text.Trim() == b.Info.TextModel ? "" : b.XModel.Text.Trim();
            if (b.Key.Password.Length > 0) c.Key = b.Key.Password;   // blank = keep the saved key
        }

        // A selected provider needs a key (except a custom/local server, which may not use one).
        foreach (var (on, id) in new[] { (Result.TranscribeEnabled, Result.TranscribeProvider), (Result.TextEnabled, Result.TextProvider) })
        {
            if (on && id != "custom" && Result.For(id).KeyProtected.Length == 0)
            {
                MessageBox.Show(this, Strings.Get("ApiNeedKey", ApiProviders.Get(id).Name), Strings.Get("ApiSettings"), MessageBoxButton.OK, MessageBoxImage.Information);
                blocks.First(b => b.Info.Id == id).Expander.IsExpanded = true;
                return;
            }
        }

        // Sending data to a provider needs an explicit yes whenever an API backend gets switched on (or its provider changes).
        var newlyOn = (Result.TranscribeEnabled && (!original.TranscribeEnabled || original.TranscribeProvider != Result.TranscribeProvider))
                      || (Result.TextEnabled && (!original.TextEnabled || original.TextProvider != Result.TextProvider));
        if (newlyOn && MessageBox.Show(this, Strings.Get("ApiConfirm"), Strings.Get("ApiSettings"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        DialogResult = true;
    }
}
