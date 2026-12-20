using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The "online services" settings page (which provider does transcription and titles/corrections, what happens when it fails)
/// with its sub-page <see cref="Access"/> (endpoint, models and key of one provider at a time). Works on a copy until
/// <see cref="TryApply"/>.
/// </summary>
sealed class ApiPage : StackPanel
{
    public ApiSettings Result { get; }
    public StackPanel Access { get; } = new();
    readonly ApiSettings original;

    // Controls of one provider, read back on OK.
    sealed record Block(ProviderInfo Info, StackPanel Panel, TextBox Endpoint, ComboBox? TModel, ComboBox? XModel, PasswordBox Key);
    readonly List<Block> blocks = [];
    TextBlock modelStatus = null!;
    readonly CheckBox tEnabled = new(), xEnabled = new();
    readonly ComboBox tProvider = new(), xProvider = new(), edit = new(), fallback = new();

    /// <summary>The online transcription provider as currently chosen; null when transcription stays on this PC.</summary>
    public string? TranscribeProvider => tEnabled.IsChecked == true ? Pick(tProvider) : null;
    public string FallbackMode => Pick(fallback);
    public event Action? TranscribeChanged;

    /// <summary>Shown in the key field while a key is stored; leaving it unchanged keeps the stored key.</summary>
    const string KeyPlaceholder = "******";

    public ApiPage(ApiSettings current, string fallbackMode)
    {
        original = current;
        Result = current.Clone();

        this.Group(Strings.Get("GroupUse"));
        this.Note(Strings.Get("ApiNotice"), "Danger");
        TaskRow(tEnabled, tProvider, "ApiSecTranscribe", Result.TranscribeEnabled, Result.TranscribeProvider, p => p.Transcribes);
        TaskRow(xEnabled, xProvider, "ApiSecText", Result.TextEnabled, Result.TextProvider, p => p.Texts);
        foreach (var (mode, label) in new[] { ("ask", "FallbackAsk"), ("always", "FallbackAlways"), ("never", "FallbackNever") })
        {
            var item = new ComboBoxItem { Content = Strings.Get(label), Tag = mode };
            fallback.Items.Add(item);
            if (mode == fallbackMode) fallback.SelectedItem = item;
        }
        if (fallback.SelectedItem == null) fallback.SelectedIndex = 0;
        this.Row(Strings.Get("FallbackMode"), fallback);

        this.Note(Strings.Get("ApiAccessHint"));

        Access.Group(Strings.Get("ApiSecProviders"));
        foreach (var info in ApiProviders.All)
        {
            var abilities = (info.Transcribes ? Strings.Get("AbilityTranscribe") : "") + (info.Transcribes && info.Texts ? " + " : "") + (info.Texts ? Strings.Get("AbilityText") : "");
            edit.Items.Add(new ComboBoxItem { Content = $"{info.Name}   ·   {abilities}", Tag = info.Id, ToolTip = UiHelp.Tip(Strings.Get("ProvTip." + info.Id)) });
        }
        Access.Row(Strings.Get("ApiProvider"), edit, icon: UiHelp.Icon(ProviderList(_ => true)));
        foreach (var info in ApiProviders.All) Access.Children.Add(BuildBlock(info).Panel);
        Access.Note(Strings.Get("ApiFallbackNote"));
        // Last on the page, with room for two lines from the start: the texts that appear while a model list loads must not change
        // the height of the page. Otherwise the scroll bar of the settings can come and go, which shifts every row (seen as a jump
        // of the key row below an open model dropdown).
        modelStatus = Access.Note("");
        modelStatus.MinHeight = 2 * modelStatus.FontSize * 1.4;

        edit.SelectionChanged += (_, _) => { modelStatus.Text = ""; foreach (var b in blocks) b.Panel.Visibility = b.Info.Id == Pick(edit) ? Visibility.Visible : Visibility.Collapsed; };
        // Choosing a provider shows its access data right below.
        tProvider.SelectionChanged += (_, _) => { Edit(Pick(tProvider)); TranscribeChanged?.Invoke(); };
        xProvider.SelectionChanged += (_, _) => Edit(Pick(xProvider));
        tEnabled.Click += (_, _) => { if (tEnabled.IsChecked == true) Edit(Pick(tProvider)); TranscribeChanged?.Invoke(); };
        xEnabled.Click += (_, _) => { if (xEnabled.IsChecked == true) Edit(Pick(xProvider)); };
        Edit(Result.TextEnabled && !Result.TranscribeEnabled ? Pick(xProvider) : Pick(tProvider));
    }

    static IEnumerable<(string, string)> ProviderList(Func<ProviderInfo, bool> filter) =>
        ApiProviders.All.Where(filter).Select(p => (p.Name, Strings.Get("ProvShort." + p.Id)));

    static string Pick(ComboBox c) => (string)((ComboBoxItem)c.SelectedItem).Tag;

    void Edit(string providerId) => edit.SelectedItem = edit.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == providerId);

    /// <summary>"[x] Transcription ?  [provider]"</summary>
    void TaskRow(CheckBox check, ComboBox combo, string textKey, bool enabled, string selected, Func<ProviderInfo, bool> filter)
    {
        foreach (var p in ApiProviders.All.Where(filter))
        {
            var item = new ComboBoxItem { Content = p.Name, Tag = p.Id, ToolTip = UiHelp.Tip(Strings.Get("ProvTip." + p.Id)) };
            combo.Items.Add(item);
            if (p.Id == selected) combo.SelectedItem = item;
        }
        if (combo.SelectedItem == null) combo.SelectedIndex = 0;
        check.Content = new TextBlock { Text = Strings.Get(textKey), TextWrapping = TextWrapping.Wrap, MaxWidth = SettingsLayout.LabelWidth - 54 };
        check.IsChecked = enabled;
        check.VerticalAlignment = VerticalAlignment.Center;
        var left = new StackPanel { Orientation = Orientation.Horizontal, Width = SettingsLayout.LabelWidth, Children = { check, UiHelp.Icon(ProviderList(filter)) } };
        DockPanel.SetDock(left, Dock.Left);
        Children.Add(new DockPanel { Margin = new Thickness(0, 3, 0, 3), Children = { left, combo } });
    }

    /// <summary>One entry of a model dropdown.</summary>
    sealed record Entry(string Id, string Note)
    {
        public override string ToString() => Id;
    }

    static List<Entry> Known(ApiProvider provider, bool transcription) =>
        ModelCatalog.Known(provider, transcription).Select(m => new Entry(m.Id, Strings.Language == "de" ? m.De : m.En)).ToList();

    Block BuildBlock(ProviderInfo info)
    {
        var cfg = Result.For(info.Id);
        var panel = new StackPanel { Visibility = Visibility.Collapsed };
        var endpoint = new TextBox { Text = cfg.Endpoint.Length > 0 ? cfg.Endpoint : info.DefaultUrl };
        panel.Row(Strings.Get("ApiEndpoint"), endpoint, Strings.Get("Tip.Endpoint"));

        ComboBox? tModel = null, xModel = null;
        // Model dropdowns: the explained models at once, plus what the provider offers for the key when first opened.
        var lists = new List<(ComboBox Box, ObservableCollection<Entry> Items, bool Transcription)>();
        ComboBox ModelBox(bool transcription, string value, string label)
        {
            var items = new ObservableCollection<Entry>(Known(info.Provider, transcription));
            var box = new ComboBox
            {
                IsEditable = true, IsTextSearchEnabled = false, ItemsSource = items,
                MaxDropDownHeight = 320
            };
            box.SetResourceReference(ItemsControl.ItemTemplateProperty, "ModelItem");
            TextSearch.SetTextPath(box, "Id");
            box.Text = value;
            lists.Add((box, items, transcription));
            var known = items.Select(m => (m.Id, m.Note)).Append(("", Strings.Get("ModelsDefault"))).ToList();
            panel.Row(label, box, icon: UiHelp.Icon(known));
            return box;
        }
        if (info.Transcribes)
            tModel = ModelBox(true, cfg.TranscribeModel.Length > 0 ? cfg.TranscribeModel : info.TranscribeModel, Strings.Get("ApiModelTranscribe"));
        if (info.Texts)
            xModel = ModelBox(false, cfg.TextModel.Length > 0 ? cfg.TextModel : info.TextModel, Strings.Get("ApiModelText"));

        var key = new PasswordBox { ToolTip = UiHelp.Tip(Strings.Get("Tip.Key")) };
        if (cfg.KeyProtected.Length > 0) key.Password = KeyPlaceholder;   // the real key is never shown, only that one is stored
        var remove = new Button { Content = Strings.Get("ApiRemoveKey") };
        panel.Row(Strings.Get("ApiKey"), SettingsLayout.WithButton(key, remove), Strings.Get("Tip.Key"));
        var state = panel.Note("", indent: SettingsLayout.LabelWidth);
        void RefreshState() => state.Text = Strings.Get(cfg.KeyProtected.Length > 0 ? "ApiKeySaved" : "ApiKeyNone");
        RefreshState();
        key.PasswordChanged += (_, _) => { if (key.Password.Length > 0 && key.Password != KeyPlaceholder) state.Text = Strings.Get("ApiKeyPending"); else RefreshState(); };
        remove.Click += (_, _) => { cfg.KeyProtected = ""; key.Clear(); RefreshState(); };

        // Ask the provider for its current models the first time a dropdown is opened (again after another key or endpoint).
        var loadedFor = "";
        async void LoadModels()
        {
            if (!ModelCatalog.CanList(info.Provider)) return;
            void Say(string text) { if (panel.Visibility == Visibility.Visible) modelStatus.Text = text; }   // not for a provider no longer shown
            var secret = key.Password.Length > 0 && key.Password != KeyPlaceholder ? key.Password : cfg.Key;
            if (secret.Length == 0 && info.Provider != ApiProvider.Custom) { Say(Strings.Get("ModelsNeedKey")); return; }
            var ep = new ApiEndpoint(info.Provider, endpoint.Text.Trim(), secret, "");
            var wanted = ep.BaseUrl + "\n" + secret;
            if (wanted == loadedFor) return;
            loadedFor = wanted;
            Say(Strings.Get("ModelsLoading"));
            try
            {
                foreach (var (box, items, transcription) in lists)
                {
                    var offered = await ModelCatalog.ListAsync(ep, transcription);
                    if (wanted != loadedFor) return;   // key or endpoint changed meanwhile
                    // Only add what is new: clearing the list of an open dropdown makes it collapse and grow again, and resets the
                    // typed text for a moment.
                    var typed = box.Text;
                    foreach (var stale in items.Where(k => k.Note.Length == 0 && !offered.Contains(k.Id)).ToList()) items.Remove(stale);   // from another key
                    foreach (var id in offered.Where(id => items.All(k => k.Id != id))) items.Add(new Entry(id, ""));
                    if (box.Text != typed) box.Text = typed;
                }
                Say(Strings.Get("ModelsLoaded", info.Name));
            }
            catch (Exception ex)
            {
                if (wanted == loadedFor) loadedFor = "";   // try again next time
                Log.Error("Loading the model list of " + info.Name + " failed", ex);
                Say(Strings.Get("ModelsFailed"));
            }
        }
        foreach (var list in lists) list.Box.DropDownOpened += (_, _) => LoadModels();

        var block = new Block(info, panel, endpoint, tModel, xModel, key);
        blocks.Add(block);
        return block;
    }

    /// <summary>
    /// Writes the page into <see cref="Result"/>. False (after telling the user, with <paramref name="show"/> opening the access page)
    /// when a key is missing or the user does not agree to send data to the provider.
    /// </summary>
    public bool TryApply(Window owner, Action show)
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
            if (b.Key.Password.Length > 0 && b.Key.Password != KeyPlaceholder) c.Key = b.Key.Password;   // placeholder or blank = keep the saved key
        }

        // A selected provider needs a key (except a custom/local server, which may not use one).
        foreach (var (on, id) in new[] { (Result.TranscribeEnabled, Result.TranscribeProvider), (Result.TextEnabled, Result.TextProvider) })
        {
            if (on && id != "custom" && Result.For(id).KeyProtected.Length == 0)
            {
                show(); Edit(id);
                JotterMessage.Show(owner, Strings.Get("ApiNeedKey", ApiProviders.Get(id).Name), Strings.Get("PageOnline"), MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
        }

        // Sending data to a provider needs an explicit yes whenever an API backend gets switched on (or its provider changes).
        var newlyOn = (Result.TranscribeEnabled && (!original.TranscribeEnabled || original.TranscribeProvider != Result.TranscribeProvider))
                      || (Result.TextEnabled && (!original.TextEnabled || original.TextProvider != Result.TextProvider));
        return !newlyOn || JotterMessage.Show(owner, Strings.Get("ApiConfirm"), Strings.Get("PageOnline"), MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }
}
