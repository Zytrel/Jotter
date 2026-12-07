using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

/// <summary>Settings dialog: UI language, speech language, audio folder, tray options. Works on a copy until OK is pressed.</summary>
public partial class SettingsWindow : Window
{
    public Settings Result { get; }

    readonly Action<ApiSettings>? apiSaved;
    readonly Action<DriveSettings>? driveSaved;
    readonly string modelsDir;
    readonly Func<ISet<string>> modelsInUse;

    /// <param name="apiSaved">Called when the API dialog is confirmed, so keys are stored right away and not only when this window is confirmed as well.</param>
    /// <param name="driveSaved">Same for the Google Drive dialog (the sign-in token must not be lost if this window is cancelled).</param>
    public SettingsWindow(Settings current, Action<ApiSettings>? apiSaved = null, Action<DriveSettings>? driveSaved = null, string modelsDir = "", Func<ISet<string>>? modelsInUse = null)
    {
        this.apiSaved = apiSaved;
        this.driveSaved = driveSaved;
        this.modelsDir = modelsDir;
        this.modelsInUse = modelsInUse ?? (() => new HashSet<string>());
        InitializeComponent();
        Result = new Settings
        {
            Folder = current.Folder, UiLanguage = current.UiLanguage, SpeechLanguage = current.SpeechLanguage,
            Api = current.Api.Clone(), Drive = current.Drive.Clone(), WhisperModel = current.WhisperModel, CheckModelUpdates = current.CheckModelUpdates, FallbackMode = current.FallbackMode, LastModelCheck = current.LastModelCheck, IgnoredModelUpdates = current.IgnoredModelUpdates.ToList(), WhisperDevice = current.WhisperDevice, Theme = current.Theme, UseLlm = current.UseLlm, CloseAction = current.CloseAction, StartInTray = current.StartInTray, BackupOriginals = current.BackupOriginals, BackupFolder = current.BackupFolder, BackupPrune = current.BackupPrune, BackupPruneValue = current.BackupPruneValue, BackupPruneUnit = current.BackupPruneUnit
        };
        Title = Strings.Get("Settings");
        UiLabel.Text = Strings.Get("UiLanguage");
        ThemeLabel.Text = Strings.Get("Theme");
        SpeechLabel.Text = Strings.Get("SpeechLanguage");
        FolderLabel.Text = Strings.Get("AudioFolder");
        BrowseBtn.Content = Strings.Get("Browse");
        LlmBox.Content = Strings.Get("UseLlm");
        UpdateBox.Content = Strings.Get("CheckModelUpdates");
        UpdateApiHint();
        FallbackLabelRow.Children.Add(UiHelp.Label(Strings.Get("FallbackMode"), Strings.Get("Tip.FallbackMode")));
        Fill(FallbackBox, [("ask", Strings.Get("FallbackAsk")), ("always", Strings.Get("FallbackAlways")), ("never", Strings.Get("FallbackNever"))], Result.FallbackMode);
        ModelsBtn.Content = Strings.Get("ModelsButton");
        ApiBtn.Content = Strings.Get("ApiButton");
        DriveBtn.Content = Strings.Get("DriveButton");
        UpdateDriveHint();
        LogBtn.Content = Strings.Get("OpenLog");
        VersionText.Text = Strings.Get("VersionLabel", VersionInfo.Text);
        VersionText.ToolTip = VersionText.Text;
        OkBtn.Content = Strings.Get("Ok");
        CancelBtn.Content = Strings.Get("Cancel");

        Fill(UiBox, [("en", "English"), ("de", "Deutsch")], Result.UiLanguage);
        Fill(ThemeBox, [("dark", Strings.Get("ThemeDark")), ("light", Strings.Get("ThemeLight")), ("system", Strings.Get("ThemeSystem"))], Result.Theme);
        var de = Strings.Language == "de";
        Fill(SpeechBox, Settings.SpeechLanguages.Select(l => (l.Code, de ? l.De : l.En)).ToArray(), Result.SpeechLanguage);
        var gpu = GpuInfo.Detect();
        var rec = WhisperModels.Recommend(gpu?.VramMb);
        ModelLabelRow.Children.Add(UiHelp.Label(Strings.Get("WhisperModel"), Strings.Get("Tip.WhisperModel")));
        Fill(ModelBox, new[] { ("auto", Strings.Get("ModelAuto", Strings.Get("Model." + rec))) }.Concat(WhisperModels.All.Select(m => (m.Id, Strings.Get("Model." + m.Id)))).ToArray(), Result.WhisperModel);
        HwText.Text = gpu == null ? Strings.Get("HwUnknown", Strings.Get("Model." + rec)) : Strings.Get("HwDetected", gpu.Name, (gpu.VramMb / 1024.0).ToString("0.#"), Strings.Get("Model." + rec));
        DeviceLabelRow.Children.Add(UiHelp.Label(Strings.Get("WhisperDevice"), Strings.Get("Tip.WhisperDevice")));
        Fill(DeviceBox, [("auto", Strings.Get("DeviceAuto")), ("gpu", Strings.Get("DeviceGpu")), ("cpu", Strings.Get("DeviceCpu"))], Result.WhisperDevice);
        FolderBox.Text = Result.Folder;
        LlmBox.IsChecked = Result.UseLlm;
        BackupBox.Content = Strings.Get("BackupOriginals"); BackupBox.ToolTip = Strings.Get("Tip.BackupOriginals");
        BackupBox.IsChecked = Result.BackupOriginals;
        BackupBrowseBtn.Content = Strings.Get("Browse");
        BackupHint.Text = Strings.Get("BackupHint");
        PruneBox.Content = Strings.Get("PruneBackups");
        PruneBox.IsChecked = Result.BackupPrune;
        PruneValueBox.Text = Result.BackupPruneValue.ToString();
        Fill(PruneUnitBox, BackupPruner.Units.Select(u => (u, Strings.Get("Unit." + u))).ToArray(), Result.BackupPruneUnit);
        PruneHint.Text = Strings.Get("PruneHint");
        UpdateBackupFolderBox();
        CloseLabelRow.Children.Add(UiHelp.Label(Strings.Get("CloseAction"), Strings.Get("Tip.CloseAction")));
        CloseBox.Content = Strings.Get("CloseToTray");
        ActiveBox.Content = Strings.Get("TrayActive");
        CloseBox.IsChecked = Result.CloseAction != "exit";
        ActiveBox.IsChecked = Result.CloseAction == "background";
        ActiveBox.IsEnabled = CloseBox.IsChecked == true;
        TrayStartBox.Content = Strings.Get("StartInTray"); TrayStartBox.ToolTip = Strings.Get("Tip.StartInTray");
        TrayStartBox.IsChecked = Result.StartInTray;
        TrayStartBox.IsEnabled = CloseBox.IsChecked == true;
        AutoBox.Content = Strings.Get("RunAtStartup"); AutoBox.ToolTip = Strings.Get("Tip.RunAtStartup");
        AutoBox.IsChecked = Autostart.IsEnabled();
        UpdateBox.IsChecked = Result.CheckModelUpdates;
    }

    static void Fill(ComboBox box, (string Code, string Label)[] items, string selected)
    {
        foreach (var (code, label) in items)
        {
            var item = new ComboBoxItem { Content = label, Tag = code };
            box.Items.Add(item);
            if (code == selected) box.SelectedItem = item;
        }
    }

    void UpdateBackupFolderBox()
    {
        BackupFolderBox.Text = Result.BackupFolder.Length > 0 ? Result.BackupFolder : Strings.Get("BackupDefaultFolder");
        BackupFolderRow.IsEnabled = BackupBox.IsChecked == true;
        PruneValueBox.IsEnabled = PruneUnitBox.IsEnabled = PruneBox.IsChecked == true;
    }

    void PruneBox_Click(object sender, RoutedEventArgs e) => UpdateBackupFolderBox();

    void BackupBox_Click(object sender, RoutedEventArgs e) => UpdateBackupFolderBox();

    void BackupBrowse_Click(object sender, RoutedEventArgs e)
    {
        var start = OriginalBackup.ResolveFolder(Result.BackupFolder, Result.Folder);
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = start != null && Directory.Exists(start) ? start : null };
        if (dlg.ShowDialog(this) == true) { Result.BackupFolder = dlg.FolderName; UpdateBackupFolderBox(); }
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(Result.Folder) ? Result.Folder : null };
        if (dlg.ShowDialog(this) == true) { Result.Folder = dlg.FolderName; FolderBox.Text = Result.Folder; }
    }

    /// <summary>With an online backend switched on, the local model/device settings only apply to the fallback; say so.</summary>
    void UpdateApiHint()
    {
        var a = Result.Api;
        if (!a.TranscribeEnabled) { ApiHintText.Visibility = Visibility.Collapsed; return; }
        ApiHintText.Text = Strings.Get("ApiOverridesLocal", Jotter.Core.ApiProviders.Get(a.TranscribeProvider).Name);
        ApiHintText.Visibility = Visibility.Visible;
    }

    void Api_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ApiSettingsWindow(Result.Api) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        Result.Api = dlg.Result;
        UpdateApiHint();
        apiSaved?.Invoke(dlg.Result.Clone());
    }

    /// <summary>With Drive on, the local audio folder above is not used; say so.</summary>
    void UpdateDriveHint()
    {
        var d = Result.Drive;
        DriveHintText.Visibility = d.Usable ? Visibility.Visible : Visibility.Collapsed;
        if (d.Usable) DriveHintText.Text = Strings.Get("DriveOverridesFolder", d.FolderPath);
    }

    void Drive_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new DriveSettingsWindow(Result.Drive) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        Result.Drive = dlg.Result;
        UpdateDriveHint();
        driveSaved?.Invoke(dlg.Result.Clone());
    }

    void Models_Click(object sender, RoutedEventArgs e) => new ModelsWindow(modelsDir, modelsInUse) { Owner = this }.ShowDialog();

    void Log_Click(object sender, RoutedEventArgs e) => LogOpener.Open();

    void CloseBox_Click(object sender, RoutedEventArgs e) { ActiveBox.IsEnabled = CloseBox.IsChecked == true; TrayStartBox.IsEnabled = CloseBox.IsChecked == true; }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result.UiLanguage = (string)((ComboBoxItem)UiBox.SelectedItem).Tag;
        Result.SpeechLanguage = (string)((ComboBoxItem)SpeechBox.SelectedItem).Tag;
        Result.WhisperModel = (string)((ComboBoxItem)ModelBox.SelectedItem).Tag;
        Result.WhisperDevice = (string)((ComboBoxItem)DeviceBox.SelectedItem).Tag;
        Result.Theme = (string)((ComboBoxItem)ThemeBox.SelectedItem).Tag;
        Result.UseLlm = LlmBox.IsChecked == true;
        Result.CloseAction = CloseBox.IsChecked != true ? "exit" : ActiveBox.IsChecked == true ? "background" : "tray";
        Result.BackupOriginals = BackupBox.IsChecked == true;
        Result.BackupPrune = PruneBox.IsChecked == true && int.TryParse(PruneValueBox.Text.Trim(), out var pv) && pv >= 1;   // an invalid number never enables deleting
        if (int.TryParse(PruneValueBox.Text.Trim(), out var pv2) && pv2 >= 1) Result.BackupPruneValue = pv2;
        Result.BackupPruneUnit = (string)((ComboBoxItem)PruneUnitBox.SelectedItem).Tag;
        Result.StartInTray = TrayStartBox.IsChecked == true;
        Result.CheckModelUpdates = UpdateBox.IsChecked == true;
        Result.FallbackMode = (string)((ComboBoxItem)FallbackBox.SelectedItem).Tag;
        try { Autostart.Set(AutoBox.IsChecked == true); }
        catch (Exception ex) { Log.Error("Run at startup could not be changed", ex); MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
        DialogResult = true;
    }
}
