using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

/// <summary>Google Drive: switch on and sign in with Google; Jotter uses its own folder "Jotter" in My Drive. Optional advanced: an own Google Cloud client. Works on a copy until OK.</summary>
public partial class DriveSettingsWindow : Window
{
    public DriveSettings Result { get; }
    readonly DriveSettings original;
    readonly string audioFolder;
    const string SecretPlaceholder = "******";
    const string HelpUrl = "https://github.com/Zytrel/Jotter#google-drive-optional";

    CheckBox enabled = null!;
    TextBox clientId = null!;
    PasswordBox secret = null!;
    TextBlock signState = null!, error = null!;
    Button signInBtn = null!, signOutBtn = null!;
    CancellationTokenSource? signInCts;
    bool signedInHere;

    public DriveSettingsWindow(DriveSettings current, string audioFolder)
    {
        this.audioFolder = audioFolder;
        InitializeComponent();
        original = current;
        Result = current.Clone();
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
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(Strings.Get("DriveHelpLink"))) { NavigateUri = new Uri(HelpUrl) };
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
        secret = new PasswordBox { Padding = Pad, Margin = new Thickness(0, 2, 0, 4) };
        if (Result.ClientSecretProtected.Length > 0) secret.Password = SecretPlaceholder;   // the stored secret is never shown
        advanced.Children.Add(secret);
        Root.Children.Add(new Expander { Header = Strings.Get("DriveAdvanced"), Content = advanced, IsExpanded = !builtIn || Result.ClientId.Length > 0, Foreground = Res("Text"), Margin = new Thickness(0, 0, 0, 16) });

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
        var expired = !Result.SignedIn && Result.ReauthNeeded;
        signState.Text = expired ? Strings.Get("DriveExpired") : Result.SignedIn
            ? Strings.Get("DriveSignedIn", Result.AccountHint.Length > 0 ? Result.AccountHint : "Google")
            : Strings.Get("DriveNotSignedIn");
        signState.Foreground = expired ? Res("Danger") : Result.SignedIn ? Res("Text") : Res("Muted");
        signInBtn.Content = Strings.Get(Result.SignedIn ? "DriveSignInAgain" : "DriveSignIn");
        signOutBtn.IsEnabled = Result.SignedIn;
    }

    /// <summary>Typed secret, else the stored one, else the built-in client's.</summary>
    string CurrentSecret => secret.Password == SecretPlaceholder ? Result.EffectiveClientSecret : secret.Password.Length > 0 ? secret.Password : GoogleClientConfig.Default.Secret;
    string CurrentClientId => clientId.Text.Trim().Length > 0 ? clientId.Text.Trim() : GoogleClientConfig.Default.Id;

    void ShowError(string? text) { error.Text = text ?? ""; error.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }

    GoogleAuth MakeAuth() => new(CurrentClientId, CurrentSecret, Result.RefreshToken);

    async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        if (CurrentClientId.Length == 0 || CurrentSecret.Length == 0) { ShowError(Strings.Get("DriveNeedClient")); return; }
        // Read before the browser opens: the token belongs to this client, whatever is typed into the fields meanwhile.
        var (id, tokenClient, typedSecret) = (clientId.Text.Trim(), CurrentClientId, secret.Password);
        var auth = new GoogleAuth(tokenClient, CurrentSecret);
        signInCts = new CancellationTokenSource();
        signInBtn.IsEnabled = signOutBtn.IsEnabled = false;
        signState.Text = Strings.Get("DriveWaitingBrowser");
        try
        {
            var token = await auth.SignInAsync(url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }), signInCts.Token);
            Result.ClientId = id; if (typedSecret.Length > 0 && typedSecret != SecretPlaceholder) Result.ClientSecret = typedSecret; Result.RefreshToken = token; Result.MarkSignedIn(tokenClient);
            signedInHere = true;
            var drive = new DriveClient(auth);
            try { Result.AccountHint = await drive.AccountEmailAsync(); } catch (Exception ex) { Log.Info("Reading the Drive account failed: " + ex.Message); }
            await ResolveFolderAsync(drive, signInCts.Token);
            Log.Info("Signed in to Google Drive");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("Google sign-in failed", ex); ShowError(ex.Message); }
        finally { signInCts = null; signInBtn.IsEnabled = true; Refresh(); }
    }

    async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        try { await MakeAuth().SignOutAsync(); } catch (Exception ex) { Log.Info("Sign-out: " + ex.Message); }
        Result.RefreshTokenProtected = ""; Result.AccountHint = ""; Result.FolderId = ""; Result.FolderPath = ""; Result.TokenClientId = ""; Result.ReauthNeeded = false;
        Log.Info("Signed out of Google Drive");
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
            var (id, sec) = GoogleClientConfig.Parse(System.IO.File.ReadAllText(dlg.FileName));
            if (id.Length == 0 || sec.Length == 0) { ShowError(Strings.Get("DriveBadJson")); return; }
            clientId.Text = id; secret.Password = sec;
        }
        catch (Exception ex) { Log.Error("Reading the client file failed", ex); ShowError(ex.Message); }
    }

    /// <summary>Finds (or creates) the folder "Jotter" in My Drive and remembers it.</summary>
    async Task ResolveFolderAsync(DriveClient drive, CancellationToken ct)
    {
        var folder = await drive.FindOrCreateRootFolderAsync(DriveSettings.FolderName, ct);
        Result.FolderId = folder.Id; Result.FolderPath = Strings.Get("DriveMyDrive") + " / " + folder.Name;
    }

    async void Ok_Click(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        var id = clientId.Text.Trim();
        // A sign-in belongs to the client it was made with: a changed id invalidates it.
        if (!signedInHere && id != original.ClientId) Result.RefreshTokenProtected = "";
        Result.ClientId = id;
        if (secret.Password.Length > 0 && secret.Password != SecretPlaceholder) Result.ClientSecret = secret.Password;
        else if (secret.Password.Length == 0) Result.ClientSecretProtected = "";   // emptied: use the built-in client again
        Result.Enabled = enabled.IsChecked == true;
        if (Result.Enabled && !Result.SignedIn) { ShowError(Strings.Get("DriveIncomplete")); return; }
        if (Result.Enabled && !AudioFolder.IsUsable(audioFolder)) { ShowError(Strings.Get("DriveNeedFolder")); return; }
        if (Result.Enabled && !original.Enabled && DriveMirror.IsInside(audioFolder)) JotterMessage.Show(this, Strings.Get("DriveMirrorWarning"), "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        if (Result.SignedIn && Result.FolderId.Length == 0)
        {
            try { await ResolveFolderAsync(new DriveClient(MakeAuth()), CancellationToken.None); }
            catch (Exception ex) { Log.Error("Choosing the Drive folder failed", ex); ShowError(ex.Message); return; }
        }
        if (!IsVisible) return;   // cancelled while the folder was looked up: a closed dialog takes no result
        DialogResult = true;
    }
}
