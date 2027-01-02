using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using System.Diagnostics;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// Google Drive: switch on and sign in with Google; Jotter uses its own folder "Jotter" in My Drive. Optional advanced: an own
/// Google Cloud client. Works on a copy until OK. The window lays out the controls; what they do is in <see cref="DriveForm"/>.
/// </summary>
public sealed class DriveSettingsWindow : Dialog
{
    readonly DriveForm form;
    public DriveSettings Result => form.Result;

    CheckBox enabled = null!, docs = null!;
    TextBox clientId = null!;
    SecretBox secret = null!;
    TextBlock signState = null!, error = null!;
    Button signInBtn = null!, signOutBtn = null!;
    ComboBox pollOpen = null!, pollTray = null!;
    CancellationTokenSource? signInCts;
    readonly StackPanel Root = new() { Margin = new Thickness(20, 16, 20, 16) };

    public DriveSettingsWindow(DriveSettings current, string audioFolder) : base(560)
    {
        form = new DriveForm(current, audioFolder, url => Jotter.Linux.Opener.Open(url));
        Title = Strings.Get("DriveTitle");
        Content = Root;
        Build();
        Closed += (_, _) => signInCts?.Cancel();
    }

    static IBrush Res(string key) => Looks.Brush(key);
    static Thickness Pad => new(6, 4, 6, 4);

    void Build()
    {
        Root.Children.Add(new TextBlock { Text = Strings.Get("DriveIntro"), TextWrapping = TextWrapping.Wrap, Foreground = Res("Muted"), Margin = new Thickness(0, 0, 0, 16) });

        enabled = new CheckBox { Content = Strings.Get("DriveEnable"), IsChecked = Result.Enabled, Foreground = Res("Text"), Margin = new Thickness(0) };
        Root.Children.Add(enabled);

        var help = Looks.Link(Strings.Get("DriveHelpLink"), () => { try { Jotter.Linux.Opener.Open(DriveForm.HelpUrl); } catch (Exception ex) { Log.Error("Opening the help link failed", ex); } });
        (help.Margin, help.HorizontalAlignment) = (new Thickness(0, 6, 0, 16), HorizontalAlignment.Left);
        Root.Children.Add(help);

        // Account area: one card, status line on top, two equally wide buttons below.
        signState = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        signInBtn = new Button { Padding = new Thickness(12, 4, 12, 4) };
        signInBtn.Click += SignIn_Click;
        signOutBtn = new Button { Content = Strings.Get("DriveSignOut"), Padding = new Thickness(12, 4, 12, 4) };
        signOutBtn.Click += SignOut_Click;
        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(signOutBtn, 2);
        buttons.Children.Add(signInBtn); buttons.Children.Add(signOutBtn);
        Root.Children.Add(new Border
        {
            Background = Res("Field"), BorderBrush = Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 12, 14, 14), Margin = new Thickness(0, 0, 0, 16),
            Child = new StackPanel { Children = { signState, buttons } }
        });

        // How often Jotter looks at Drive by the clock: one list for the open window, one for the tray.
        var polls = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        polls.ColumnDefinitions.Add(new ColumnDefinition());
        polls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        polls.RowDefinitions.Add(new RowDefinition());
        polls.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        polls.RowDefinitions.Add(new RowDefinition());
        pollOpen = PollRow(polls, 0, "DrivePollOpen", form.PollOpenChoices, form.PollOpen);
        pollTray = PollRow(polls, 2, "DrivePollTray", form.PollTrayChoices, form.PollTray);
        Root.Children.Add(polls);

        docs = new CheckBox { Content = Strings.Get("DriveDocs"), IsChecked = form.Docs, Foreground = Res("Text"), Margin = new Thickness(0) };
        docs.Click += Docs_Click;
        Root.Children.Add(docs);
        Root.Children.Add(new TextBlock { Text = Strings.Get("DriveDocsNote"), TextWrapping = TextWrapping.Wrap, Foreground = Res("Muted"), FontSize = 12, Margin = new Thickness(0, 6, 0, 16) });

        var advanced = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var builtIn = GoogleClientConfig.HasDefault;
        advanced.Children.Add(new TextBlock { Text = Strings.Get(builtIn ? "DriveBuiltIn" : "DriveNoBuiltIn"), TextWrapping = TextWrapping.Wrap, Foreground = builtIn ? Res("SecondaryText") : Res("Muted"), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) });
        var import = new Button { Content = Strings.Get("DriveImportJson"), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        import.Click += Import_Click;
        advanced.Children.Add(import);
        advanced.Children.Add(UiHelp.Label(Strings.Get("DriveClientId"), Strings.Get("Tip.DriveClient")));
        clientId = new TextBox { Text = Result.ClientId, Padding = Pad, Margin = new Thickness(0, 2, 0, 8) };
        advanced.Children.Add(clientId);
        advanced.Children.Add(UiHelp.Label(Strings.Get("DriveClientSecret"), Strings.Get("Tip.DriveClient")));
        secret = new SecretBox { Padding = Pad, Margin = new Thickness(0, 2, 0, 4), Password = form.SecretFieldAtStart };   // the stored secret is never shown
        advanced.Children.Add(secret);
        Root.Children.Add(new Expander { Header = Strings.Get("DriveAdvanced"), Content = advanced, IsExpanded = form.AdvancedOpen, Foreground = Res("Text"), Margin = new Thickness(0, 0, 0, 16) });

        error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("Danger"), IsVisible = false, Margin = new Thickness(0, 0, 0, 8) };
        Root.Children.Add(error);

        var ok = new Button { Content = Strings.Get("Ok"), Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        ok.Click += Ok_Click;
        var cancel = new Button { Content = Strings.Get("Cancel"), Padding = new Thickness(18, 5, 18, 5), IsCancel = true };
        Root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        Refresh();
    }

    static ComboBox PollRow(Grid grid, int row, string key, IReadOnlyList<(int Minutes, string Text)> choices, int chosen)
    {
        var label = UiHelp.Label(Strings.Get(key), Strings.Get("Tip." + key));
        label.VerticalAlignment = VerticalAlignment.Center;
        var box = new ComboBox { Name = key + "Box" };
        foreach (var (minutes, text) in choices)
        {
            var item = new ComboBoxItem { Content = text, Tag = minutes };
            box.Items.Add(item);
            if (minutes == chosen) box.SelectedItem = item;
        }
        Grid.SetRow(label, row); Grid.SetRow(box, row); Grid.SetColumn(box, 1);
        grid.Children.Add(label); grid.Children.Add(box);
        return box;
    }

    static int Picked(ComboBox box) => (int)((ComboBoxItem)box.SelectedItem!).Tag!;

    void Refresh()
    {
        signState.Text = form.StateText;
        signState.Foreground = form.Expired ? Res("Danger") : Result.SignedIn ? Res("Text") : Res("Muted");
        signInBtn.Content = form.SignInText;
        signOutBtn.IsEnabled = Result.SignedIn;
    }

    void ShowError(string? text) { error.Text = text ?? ""; error.IsVisible = !(string.IsNullOrEmpty(text)); }

    async void SignIn_Click(object? sender, RoutedEventArgs e)
    {
        ShowError(null);
        signInCts = new CancellationTokenSource();
        signInBtn.IsEnabled = signOutBtn.IsEnabled = false;
        signState.Text = Strings.Get("DriveWaitingBrowser");
        try { ShowError(await form.SignInAsync(clientId.TextOf(), secret.Password, signInCts.Token)); }
        finally { signInCts = null; signInBtn.IsEnabled = true; Refresh(); }
    }

    async void SignOut_Click(object? sender, RoutedEventArgs e)
    {
        await form.SignOutAsync(clientId.TextOf(), secret.Password);
        Refresh();
    }

    /// <summary>Takes id and secret from the JSON file that Google Cloud offers as download for the client.</summary>
    async void Import_Click(object? sender, RoutedEventArgs e)
    {
        ShowError(null);
        if (await Pick.JsonAsync(this, Strings.Get("DriveImportJson")) is not { } file) return;
        try
        {
            var (id, sec, problem) = DriveForm.ReadClientFile(File.ReadAllText(file));
            if (problem != null) { ShowError(problem); return; }
            clientId.Text = id; secret.Password = sec;
        }
        catch (Exception ex) { Log.Error("Reading the client file failed", ex); ShowError(ex.Message); }
    }

    /// <summary>Switched off: what happens to the docs that are there? Cancel leaves the option on; nothing happens before OK.</summary>
    async void Docs_Click(object? sender, RoutedEventArgs e)
    {
        if (docs.IsChecked == true || !form.AsksAboutDocs(enabled.IsChecked == true)) { form.TrashDocs = false; return; }
        var dlg = new ConfirmWindow(Strings.Get("DriveDocs"), Strings.Get("DriveDocsOff"), Strings.Get("DriveDocsKeep"), Strings.Get("Cancel"), remember: false, other: Strings.Get("Delete"));
        if (await dlg.ShowAsync(this)) form.TrashDocs = dlg.Other;
        else docs.IsChecked = true;
    }

    async void Ok_Click(object? sender, RoutedEventArgs e)
    {
        ShowError(null);
        (form.PollOpen, form.PollTray) = (Picked(pollOpen), Picked(pollTray));
        form.Docs = docs.IsChecked == true;
        if (form.Accept(clientId.TextOf(), secret.Password, enabled.IsChecked == true, out var mirrorWarning) is { } missing) { ShowError(missing); return; }
        if (mirrorWarning) await JotterMessage.AskAsync(this, Strings.Get("DriveMirrorWarning"));
        if (await form.FinishAsync() is { } failed) { ShowError(failed); return; }
        if (!IsVisible) return;   // cancelled while the folder was looked up: a closed dialog takes no result
        DialogResult = true;
    }
}
