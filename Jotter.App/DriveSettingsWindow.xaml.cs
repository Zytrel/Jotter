using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// Google Drive: switch on and sign in with Google; Jotter uses its own folder "Jotter" in My Drive. Optional advanced: an own
/// Google Cloud client. Works on a copy until OK. The window lays out the controls; what they do is in <see cref="DriveForm"/>.
/// </summary>
public partial class DriveSettingsWindow : Window
{
    readonly DriveForm form;
    public DriveSettings Result => form.Result;

    CheckBox enabled = null!;
    TextBox clientId = null!;
    PasswordBox secret = null!;
    TextBlock signState = null!, error = null!;
    Button signInBtn = null!, signOutBtn = null!;
    CancellationTokenSource? signInCts;

    public DriveSettingsWindow(DriveSettings current, string audioFolder)
    {
        form = new DriveForm(current, audioFolder, url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
        InitializeComponent();
        Title = Strings.Get("DriveTitle");
        Build();
        Closed += (_, _) => signInCts?.Cancel();
    }

    static System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)Application.Current.FindResource(key);
    static Thickness Pad => new(6, 4, 6, 4);

    void Build()
    {
        ToolTipService.SetShowDuration(Root, 40000);
        Root.Children.Add(new TextBlock { Text = Strings.Get("DriveIntro"), TextWrapping = TextWrapping.Wrap, Foreground = Res("Muted"), Margin = new Thickness(0, 0, 0, 16) });

        enabled = new CheckBox { Content = Strings.Get("DriveEnable"), IsChecked = Result.Enabled, Foreground = Res("Text"), Margin = new Thickness(0) };
        Root.Children.Add(enabled);

        var help = new TextBlock { Margin = new Thickness(0, 6, 0, 16) };
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(Strings.Get("DriveHelpLink"))) { NavigateUri = new Uri(DriveForm.HelpUrl) };
        link.RequestNavigate += (_, e) => { try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch (Exception ex) { Log.Error("Opening the help link failed", ex); } };
        help.Inlines.Add(link);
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

        var advanced = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var builtIn = GoogleClientConfig.HasDefault;
        advanced.Children.Add(new TextBlock { Text = Strings.Get(builtIn ? "DriveBuiltIn" : "DriveNoBuiltIn"), TextWrapping = TextWrapping.Wrap, Foreground = builtIn ? Res("Accent") : Res("Muted"), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) });
        var import = new Button { Content = Strings.Get("DriveImportJson"), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        import.Click += Import_Click;
        advanced.Children.Add(import);
        advanced.Children.Add(UiHelp.Label(Strings.Get("DriveClientId"), Strings.Get("Tip.DriveClient")));
        clientId = new TextBox { Text = Result.ClientId, Padding = Pad, Margin = new Thickness(0, 2, 0, 8) };
        advanced.Children.Add(clientId);
        advanced.Children.Add(UiHelp.Label(Strings.Get("DriveClientSecret"), Strings.Get("Tip.DriveClient")));
        secret = new PasswordBox { Padding = Pad, Margin = new Thickness(0, 2, 0, 4), Password = form.SecretFieldAtStart };   // the stored secret is never shown
        advanced.Children.Add(secret);
        Root.Children.Add(new Expander { Header = Strings.Get("DriveAdvanced"), Content = advanced, IsExpanded = form.AdvancedOpen, Foreground = Res("Text"), Margin = new Thickness(0, 0, 0, 16) });

        error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("Danger"), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
        Root.Children.Add(error);

        var ok = new Button { Content = Strings.Get("Ok"), Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        ok.Click += Ok_Click;
        var cancel = new Button { Content = Strings.Get("Cancel"), Padding = new Thickness(18, 5, 18, 5), IsCancel = true };
        Root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        Refresh();
    }

    void Refresh()
    {
        signState.Text = form.StateText;
        signState.Foreground = form.Expired ? Res("Danger") : Result.SignedIn ? Res("Text") : Res("Muted");
        signInBtn.Content = form.SignInText;
        signOutBtn.IsEnabled = Result.SignedIn;
    }

    void ShowError(string? text) { error.Text = text ?? ""; error.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }

    async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        signInCts = new CancellationTokenSource();
        signInBtn.IsEnabled = signOutBtn.IsEnabled = false;
        signState.Text = Strings.Get("DriveWaitingBrowser");
        try { ShowError(await form.SignInAsync(clientId.Text, secret.Password, signInCts.Token)); }
        finally { signInCts = null; signInBtn.IsEnabled = true; Refresh(); }
    }

    async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        await form.SignOutAsync(clientId.Text, secret.Password);
        Refresh();
    }

    /// <summary>Takes id and secret from the JSON file that Google Cloud offers as download for the client.</summary>
    void Import_Click(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "JSON (*.json)|*.json", Title = Strings.Get("DriveImportJson") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var (id, sec, problem) = DriveForm.ReadClientFile(System.IO.File.ReadAllText(dlg.FileName));
            if (problem != null) { ShowError(problem); return; }
            clientId.Text = id; secret.Password = sec;
        }
        catch (Exception ex) { Log.Error("Reading the client file failed", ex); ShowError(ex.Message); }
    }

    async void Ok_Click(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        if (form.Accept(clientId.Text, secret.Password, enabled.IsChecked == true, out var mirrorWarning) is { } missing) { ShowError(missing); return; }
        if (mirrorWarning) JotterMessage.Show(this, Strings.Get("DriveMirrorWarning"), "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        if (await form.FinishAsync() is { } failed) { ShowError(failed); return; }
        if (!IsVisible) return;   // cancelled while the folder was looked up: a closed dialog takes no result
        DialogResult = true;
    }
}
