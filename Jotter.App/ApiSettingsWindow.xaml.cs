using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>API backends for transcription and for titles/corrections. Works on a copy until OK is pressed.</summary>
public partial class ApiSettingsWindow : Window
{
    public ApiSettings Result { get; }
    readonly ApiSettings original;
    bool loading = true;

    public ApiSettingsWindow(ApiSettings current)
    {
        InitializeComponent();
        original = current;
        Result = current.Clone();
        Title = Strings.Get("ApiSettings");
        Notice.Text = Strings.Get("ApiNotice");
        TEnabled.Content = Strings.Get("ApiTranscribe");
        XEnabled.Content = Strings.Get("ApiText");
        foreach (var l in new[] { TEndpointLabel, XEndpointLabel }) l.Text = Strings.Get("ApiEndpoint");
        foreach (var l in new[] { TModelLabel, XModelLabel }) l.Text = Strings.Get("ApiModel");
        XStyleLabel.Text = Strings.Get("ApiStyle");
        TKeyLabel.Text = Strings.Get("ApiKey") + " " + (Result.TranscribeKeyProtected.Length > 0 ? Strings.Get("ApiKeySaved") : Strings.Get("ApiKeyNone"));
        XKeyLabel.Text = Strings.Get("ApiKey") + " " + (Result.TextKeyProtected.Length > 0 ? Strings.Get("ApiKeySaved") : Strings.Get("ApiKeyNone"));
        TRemove.Content = XRemove.Content = Strings.Get("ApiRemoveKey");
        FallbackNote.Text = Strings.Get("ApiFallbackNote");
        OkBtn.Content = Strings.Get("Ok");
        CancelBtn.Content = Strings.Get("Cancel");

        TEnabled.IsChecked = Result.TranscribeEnabled;
        TEndpoint.Text = Result.TranscribeEndpoint;
        TModel.Text = Result.TranscribeModel;
        XEnabled.IsChecked = Result.TextEnabled;
        foreach (var (code, label) in new[] { ("openai", Strings.Get("ApiStyleOpenAi")), ("anthropic", "Anthropic") })
        {
            var item = new ComboBoxItem { Content = label, Tag = code };
            XStyle.Items.Add(item);
            if (code == Result.TextStyle) XStyle.SelectedItem = item;
        }
        XEndpoint.Text = Result.TextEndpoint;
        XModel.Text = Result.TextModel;
        loading = false;
    }

    /// <summary>Switching the style replaces endpoint/model only while they still hold the other style's defaults.</summary>
    void XStyle_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || XStyle.SelectedItem is not ComboBoxItem i) return;
        var anthropic = (string)i.Tag == "anthropic";
        if (XEndpoint.Text is ApiSettings.OpenAiUrl or ApiSettings.AnthropicUrl or "") XEndpoint.Text = anthropic ? ApiSettings.AnthropicUrl : ApiSettings.OpenAiUrl;
        if (XModel.Text is ApiSettings.OpenAiTextModel or ApiSettings.AnthropicModel or "") XModel.Text = anthropic ? ApiSettings.AnthropicModel : ApiSettings.OpenAiTextModel;
    }

    void TRemove_Click(object sender, RoutedEventArgs e) { Result.TranscribeKeyProtected = ""; TKey.Clear(); TKeyLabel.Text = Strings.Get("ApiKey") + " " + Strings.Get("ApiKeyNone"); }
    void XRemove_Click(object sender, RoutedEventArgs e) { Result.TextKeyProtected = ""; XKey.Clear(); XKeyLabel.Text = Strings.Get("ApiKey") + " " + Strings.Get("ApiKeyNone"); }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result.TranscribeEnabled = TEnabled.IsChecked == true;
        Result.TranscribeEndpoint = TEndpoint.Text.Trim();
        Result.TranscribeModel = TModel.Text.Trim();
        if (TKey.Password.Length > 0) Result.TranscribeKey = TKey.Password;   // blank = keep the saved key
        Result.TextEnabled = XEnabled.IsChecked == true;
        Result.TextStyle = (string)((ComboBoxItem)XStyle.SelectedItem).Tag;
        Result.TextEndpoint = XEndpoint.Text.Trim();
        Result.TextModel = XModel.Text.Trim();
        if (XKey.Password.Length > 0) Result.TextKey = XKey.Password;

        // Sending data to a provider needs an explicit yes whenever an API backend gets switched on.
        var newlyOn = (Result.TranscribeEnabled && !original.TranscribeEnabled) || (Result.TextEnabled && !original.TextEnabled);
        if (newlyOn && MessageBox.Show(this, Strings.Get("ApiConfirm"), Strings.Get("ApiSettings"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        DialogResult = true;
    }
}
