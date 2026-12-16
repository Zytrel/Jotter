using System.Windows;
using System.Windows.Controls;
using Jotter.Core;
using Microsoft.VisualBasic;

namespace Jotter.App;

/// <summary>Browse Google Drive and pick any folder (or paste a folder link / id). Double-click opens a folder, "Select this folder" confirms the one shown on top.</summary>
public partial class DriveFolderWindow : Window
{
    readonly DriveClient client;
    readonly List<(string Id, string Name)> stack = [];
    List<DriveFile> shown = [];

    public string FolderId => stack[^1].Id;
    public string FolderPath => string.Join(" / ", stack.Select(s => s.Name));

    public DriveFolderWindow(DriveClient client, string? startId, string? startPath)
    {
        InitializeComponent();
        this.client = client;
        Title = Strings.Get("DriveChooseFolder");
        OkBtn.Content = Strings.Get("DriveSelectThis");
        CancelBtn.Content = Strings.Get("Cancel");
        UpBtn.Content = Strings.Get("DriveUp");
        NewBtn.Content = Strings.Get("DriveNewFolder");
        PasteLabel.Text = Strings.Get("DrivePasteLabel");
        GoBtn.Content = Strings.Get("DriveGo");
        stack.Add(("root", Strings.Get("DriveMyDrive")));
        Loaded += async (_, _) =>
        {
            // Open where the current choice is (a pasted/shared folder has no known parents, so it is opened on its own).
            if (!string.IsNullOrEmpty(startId) && startId != "root") { stack.Clear(); stack.Add((startId, string.IsNullOrEmpty(startPath) ? startId : startPath.Split(" / ")[^1])); }
            await LoadAsync();
        };
    }

    async Task LoadAsync()
    {
        PathText.Text = Strings.Get("DriveCurrent", FolderPath);
        UpBtn.IsEnabled = stack.Count > 1;
        IsEnabled = false; ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            shown = (await client.ListAsync(FolderId, true)).Where(f => f.IsFolder).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            FolderList.ItemsSource = shown.Select(f => "📁  " + f.Name).ToList();
        }
        catch (Exception ex)
        {
            Log.Error("Listing Drive folders failed", ex);
            FolderList.ItemsSource = null;
            ErrorText.Text = ex.Message; ErrorText.Visibility = Visibility.Visible;
        }
        finally { IsEnabled = true; }
    }

    async void FolderList_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FolderList.SelectedIndex < 0 || FolderList.SelectedIndex >= shown.Count) return;
        var f = shown[FolderList.SelectedIndex];
        stack.Add((f.Id, f.Name));
        await LoadAsync();
    }

    async void Up_Click(object sender, RoutedEventArgs e)
    {
        if (stack.Count > 1) stack.RemoveAt(stack.Count - 1);
        await LoadAsync();
    }

    async void New_Click(object sender, RoutedEventArgs e)
    {
        var name = Interaction.InputBox(Strings.Get("DriveNewFolderPrompt"), Strings.Get("DriveNewFolder"), "");
        if (string.IsNullOrWhiteSpace(name)) return;
        try { var f = await client.CreateFolderAsync(FolderId, name.Trim()); stack.Add((f.Id, f.Name)); }
        catch (Exception ex) { Log.Error("Creating the Drive folder failed", ex); ErrorText.Text = ex.Message; ErrorText.Visibility = Visibility.Visible; return; }
        await LoadAsync();
    }

    async void Go_Click(object sender, RoutedEventArgs e)
    {
        var id = DriveClient.ParseFolderId(PasteBox.Text);
        if (id == null) { ErrorText.Text = Strings.Get("DriveBadLink"); ErrorText.Visibility = Visibility.Visible; return; }
        try
        {
            var f = await client.GetAsync(id);
            if (!f.IsFolder && id != "root") { ErrorText.Text = Strings.Get("DriveNotFolder"); ErrorText.Visibility = Visibility.Visible; return; }
            stack.Clear(); stack.Add((f.Id, id == "root" ? Strings.Get("DriveMyDrive") : f.Name));
        }
        catch (Exception ex) { Log.Error("Opening the pasted Drive folder failed", ex); ErrorText.Text = ex.Message; ErrorText.Visibility = Visibility.Visible; return; }
        PasteBox.Clear();
        await LoadAsync();
    }

    void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
