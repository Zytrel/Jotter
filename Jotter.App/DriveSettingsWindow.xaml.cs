using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

/// <summary>Google Drive: switch on, own Google Cloud client (id + secret), sign in, and choose any Drive folder. Works on a copy until OK.</summary>
public partial class DriveSettingsWindow : Window
{
    public DriveSettings Result { get; }
    readonly DriveSettings original;
    const string SecretPlaceholder = "******";
    const string HelpUrl = "https://github.com/Zytrel/Jotter#google-drive-optional";

    CheckBox enabled = null!;
    TextBox clientId = null!;
    PasswordBox secret = null!;
    TextBlock signState = null!, error = null!;
    TextBox folderText = null!;
    Button signInBtn = null!, signOutBtn = null!, folderBtn = null!;
    CancellationTokenSource? signInCts;
    bool signedInHere;

    public DriveSettingsWindow(DriveSettings current)
    {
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
        Root.Children.Add(new TextBlock { Text = Strings.Get("DriveIntro"), TextWrapping = TextWrapping.Wrap, Foreground = Res("Muted"), Margin = new Thickness(0, 0, 0, 12) });

        enabled = new CheckBox { Content = Strings.Get("DriveEnable"), IsChecked = Result.Enabled, Foreground = Res("Text"), Margin = new Thickness(0, 0, 0, 4) };
        Root.Children.Add(enabled);

        var help = new TextBlock { Margin = new Thickness(0, 4, 0, 10) };
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(Strings.Get("DriveHelpLink"))) { NavigateUri = new Uri(HelpUrl) };
        link.RequestNavigate += (_, e) => { try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch (Exception ex) { Log.Error("Opening the help link failed", ex); } };
        help.Inlines.Add(link);
        Root.Children.Add(help);

        Root.Children.Add(UiHelp.Label(Strings.Get("DriveClientId"), Strings.Get("Tip.DriveClient")));
        clientId = new TextBox { Text = Result.ClientId, Padding = Pad, Margin = new Thickness(0, 2, 0, 8) };
        Root.Children.Add(clientId);

        Root.Children.Add(UiHelp.Label(Strings.Get("DriveClientSecret"), Strings.Get("Tip.DriveClient")));
        secret = new PasswordBox { Padding = Pad, Margin = new Thickness(0, 2, 0, 12) };
        if (Result.ClientSecretProtected.Length > 0) secret.Password = SecretPlaceholder;   // the stored secret is never shown
        Root.Children.Add(secret);

        signState = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        Root.Children.Add(signState);
        signInBtn = new Button { Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        signInBtn.Click += SignIn_Click;
        signOutBtn = new Button { Content = Strings.Get("DriveSignOut"), Padding = new Thickness(12, 4, 12, 4) };
        signOutBtn.Click += SignOut_Click;
        Root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14), Children = { signInBtn, signOutBtn } });

        Root.Children.Add(UiHelp.Label(Strings.Get("DriveFolder"), Strings.Get("Tip.DriveFolder")));
        folderText = new TextBox { IsReadOnly = true, Padding = Pad };
        folderBtn = new Button { Content = Strings.Get("DriveChoose"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        folderBtn.Click += Folder_Click;
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 10) };
        DockPanel.SetDock(folderBtn, Dock.Right);
        row.Children.Add(folderBtn); row.Children.Add(folderText);
        Root.Children.Add(row);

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
        signState.Text = Result.SignedIn
            ? Strings.Get("DriveSignedIn", Result.AccountHint.Length > 0 ? Result.AccountHint : "Google")
            : Strings.Get("DriveNotSignedIn");
        signState.Foreground = Result.SignedIn ? Res("Text") : Res("Muted");
        signInBtn.Content = Strings.Get(Result.SignedIn ? "DriveSignInAgain" : "DriveSignIn");
        signOutBtn.IsEnabled = Result.SignedIn;
        folderBtn.IsEnabled = Result.SignedIn;
        folderText.Text = Result.FolderId.Length > 0 ? Result.FolderPath : Strings.Get("DriveNoFolder");
    }

    string CurrentSecret => secret.Password == SecretPlaceholder ? Result.ClientSecret : secret.Password;

    void ShowError(string? text) { error.Text = text ?? ""; error.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }

    GoogleAuth MakeAuth() => new(clientId.Text.Trim(), CurrentSecret, Result.RefreshToken);

    async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        if (clientId.Text.Trim().Length == 0 || CurrentSecret.Length == 0) { ShowError(Strings.Get("DriveNeedClient")); return; }
        var auth = new GoogleAuth(clientId.Text.Trim(), CurrentSecret);
        signInCts = new CancellationTokenSource();
        signInBtn.IsEnabled = signOutBtn.IsEnabled = folderBtn.IsEnabled = false;
        signState.Text = Strings.Get("DriveWaitingBrowser");
        try
        {
            var token = await auth.SignInAsync(url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }), signInCts.Token);
            Result.ClientId = clientId.Text.Trim(); Result.ClientSecret = CurrentSecret; Result.RefreshToken = token;
            signedInHere = true;
            try { Result.AccountHint = await new DriveClient(auth).AccountEmailAsync(); } catch (Exception ex) { Log.Info("Reading the Drive account failed: " + ex.Message); }
            Log.Info("Signed in to Google Drive");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("Google sign-in failed", ex); ShowError(ex.Message); }
        finally { signInCts = null; signInBtn.IsEnabled = true; Refresh(); }
    }

    async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        try { await MakeAuth().SignOutAsync(); } catch (Exception ex) { Log.Info("Sign-out: " + ex.Message); }
        Result.RefreshTokenProtected = ""; Result.AccountHint = "";
        Log.Info("Signed out of Google Drive");
        Refresh();
    }

    void Folder_Click(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        var dlg = new DriveFolderWindow(new DriveClient(MakeAuth()), Result.FolderId, Result.FolderPath) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        Result.FolderId = dlg.FolderId; Result.FolderPath = dlg.FolderPath;
        Refresh();
    }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        var id = clientId.Text.Trim();
        // A sign-in belongs to the client it was made with: a changed id invalidates it.
        if (!signedInHere && id != original.ClientId) Result.RefreshTokenProtected = "";
        Result.ClientId = id; Result.ClientSecret = CurrentSecret;
        Result.Enabled = enabled.IsChecked == true;
        if (Result.Enabled && !(Result.SignedIn && Result.FolderId.Length > 0)) { ShowError(Strings.Get("DriveIncomplete")); return; }
        DialogResult = true;
    }
}
