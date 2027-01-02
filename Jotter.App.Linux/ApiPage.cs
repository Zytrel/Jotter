using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using System.Collections.ObjectModel;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The "online services" settings page (which provider does transcription and titles/corrections, what happens when it fails)
/// with its sub-page <see cref="Access"/> (endpoint, models and key of one provider at a time). Works on a copy until
/// <see cref="TryApplyAsync"/>. The rules (keys, what OK checks) are in <see cref="ApiForm"/>.
/// </summary>
sealed class ApiPage : StackPanel
{
    readonly ApiForm form;
    public ApiSettings Result => form.Result;
    public StackPanel Access { get; } = new();

    // Controls of one provider, read back on OK.
    sealed record Block(ProviderInfo Info, StackPanel Panel, TextBox Endpoint, ComboBox? TModel, ComboBox? XModel, SecretBox Key);
    readonly List<Block> blocks = [];
    TextBlock modelStatus = null!;
    readonly CheckBox tEnabled = new(), xEnabled = new();
    readonly ComboBox tProvider = new(), xProvider = new(), edit = new(), fallback = new();

    /// <summary>The online transcription provider as currently chosen; null when transcription stays on this PC.</summary>
    public string? TranscribeProvider => tEnabled.IsChecked == true ? Pick(tProvider) : null;
    /// <summary>The provider that makes titles and corrections as currently chosen; null when that stays on this PC.</summary>
    public string? TextProvider => xEnabled.IsChecked == true ? Pick(xProvider) : null;
    readonly CheckBox longOnly = new();
    readonly TextBlock longNote;
    /// <summary>Only the long recordings go online: the local model does the others.</summary>
    public bool SendsLongOnly => tEnabled.IsChecked == true && longOnly.IsChecked == true;
    public string FallbackMode => Pick(fallback);
    /// <summary>The providers that are in use as currently chosen.</summary>
    public IReadOnlyList<string> Providers => new[] { TranscribeProvider, TextProvider }.OfType<string>().Distinct().ToList();
    public event Action? TranscribeChanged;
    /// <summary>Another choice of who does what, or of what happens when a service fails.</summary>
    public event Action? Changed;

    public ApiPage(ApiSettings current, string fallbackMode)
    {
        form = new ApiForm(current);

        this.Group(Strings.Get("GroupUse"));
        this.Note(Strings.Get("ApiNotice"), "Danger");
        TaskRow(tEnabled, tProvider, "ApiSecTranscribe", Result.TranscribeEnabled, Result.TranscribeProvider, p => p.Transcribes);
        this.Check(longOnly, Strings.Get("CloudLongOnly"), Strings.Get("Tip.CloudLongOnly"), SettingsLayout.Indent);
        longOnly.IsChecked = Result.LongOnly;
        longNote = this.Note("", "SecondaryText");
        TaskRow(xEnabled, xProvider, "ApiSecText", Result.TextEnabled, Result.TextProvider, p => p.Texts);
        Children.Add(HelpLink());
        foreach (var (mode, label) in ApiForm.FallbackModes)
        {
            var item = new ComboBoxItem { Content = label, Tag = mode };
            fallback.Items.Add(item);
            if (mode == fallbackMode) fallback.SelectedItem = item;
        }
        if (fallback.SelectedItem == null) fallback.SelectedIndex = 0;
        this.Row(Strings.Get("FallbackMode"), fallback);

        this.Note(Strings.Get("ApiAccessHint"));

        Access.Group(Strings.Get("ApiSecProviders"));
        foreach (var info in ApiProviders.All)
        {
            edit.Items.Add(new ComboBoxItem { Content = $"{info.Name}   ·   {ApiForm.Abilities(info)}", Tag = info.Id, [ToolTip.TipProperty] = UiHelp.Tip(Strings.Get("ProvTip." + info.Id)) });
        }
        Access.Row(Strings.Get("ApiProvider"), edit, icon: UiHelp.Icon(ProviderList(_ => true)));
        foreach (var info in ApiProviders.All) Access.Children.Add(BuildBlock(info).Panel);
        var keys = Access.Note(Strings.Get("ApiFallbackNote"));
        // Said only once the page is looked at: a locked keyring may ask for its password.
        Access.PropertyChanged += async (_, e) =>
        {
            if (e.Property != IsVisibleProperty || !Access.IsVisible || SecretStores.Current is not Jotter.Linux.KeyringSecretStore store || await Task.Run(() => store.CanRead)) return;
            keys.Text = Strings.Get("NoKeyring");
            keys.Follow(TextBlock.ForegroundProperty, "Danger");
        };
        // Last on the page, with room for two lines from the start: the texts that appear while a model list loads must not change
        // the height of the page. Otherwise the scroll bar of the settings can come and go, which shifts every row (seen as a jump
        // of the key row below an open model dropdown).
        modelStatus = Access.Note("");
        modelStatus.MinHeight = 2 * modelStatus.FontSize * 1.4;

        edit.SelectionChanged += (_, _) => { modelStatus.Text = ""; foreach (var b in blocks) b.Panel.IsVisible = b.Info.Id == Pick(edit); };
        // Choosing a provider shows its access data right below.
        tProvider.SelectionChanged += (_, _) => { Edit(Pick(tProvider)); TranscribeChanged?.Invoke(); };
        xProvider.SelectionChanged += (_, _) => Edit(Pick(xProvider));
        tEnabled.Click += (_, _) => { if (tEnabled.IsChecked == true) Edit(Pick(tProvider)); TranscribeChanged?.Invoke(); };
        xEnabled.Click += (_, _) => { if (xEnabled.IsChecked == true) Edit(Pick(xProvider)); };
        foreach (var box in new[] { tProvider, xProvider }) box.SelectionChanged += (_, _) => Changed?.Invoke();
        foreach (var box in new[] { tEnabled, xEnabled }) box.Click += (_, _) => Changed?.Invoke();
        fallback.SelectionChanged += (_, _) => Changed?.Invoke();
        longOnly.Click += (_, _) => TranscribeChanged?.Invoke();
        TranscribeChanged += ShowUse;
        ShowUse();
        Edit(form.FirstShown(Pick(tProvider), Pick(xProvider)));
    }

    /// <summary>"Long recordings only" is a part of the online transcription and greyed out without it. Says what goes where.</summary>
    void ShowUse()
    {
        longOnly.IsEnabled = tEnabled.IsChecked == true;
        longNote.Text = SendsLongOnly ? Strings.Get("ApiLongOnly", ApiProviders.Get(Pick(tProvider)).Name) : "";
        longNote.IsVisible = SendsLongOnly;
    }

    /// <summary>"How to get API keys": opens the window with the key pages of the providers.</summary>
    static Button HelpLink()
    {
        Button link = null!;
        link = Looks.Link(Strings.Get("KeyHelpTitle"), async () => await new ApiKeyHelpWindow().ShowAsync(Dialog.Of(link)));
        (link.Margin, link.HorizontalAlignment) = (new Thickness(Look.IsModern ? 4 : 0, 6, 0, 8), HorizontalAlignment.Left);
        return link;
    }

    static IEnumerable<(string, string)> ProviderList(Func<ProviderInfo, bool> filter) =>
        ApiProviders.All.Where(filter).Select(p => (p.Name, Strings.Get("ProvShort." + p.Id)));

    static string Pick(ComboBox c) => (string)((ComboBoxItem)c.SelectedItem!).Tag!;

    void Edit(string providerId) => edit.SelectedItem = edit.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag! == providerId);

    /// <summary>"[x] Transcription ?  [provider]"</summary>
    void TaskRow(CheckBox check, ComboBox combo, string textKey, bool enabled, string selected, Func<ProviderInfo, bool> filter)
    {
        foreach (var p in ApiProviders.All.Where(filter))
        {
            var item = new ComboBoxItem { Content = p.Name, Tag = p.Id, [ToolTip.TipProperty] = UiHelp.Tip(Strings.Get("ProvTip." + p.Id)) };
            combo.Items.Add(item);
            if (p.Id == ApiProviders.Get(selected).Id) combo.SelectedItem = item;
        }
        if (combo.SelectedItem == null) combo.SelectedIndex = 0;
        check.Content = new TextBlock { Text = Strings.Get(textKey), TextWrapping = TextWrapping.Wrap, MaxWidth = SettingsLayout.LabelWidth - 54 };
        check.IsChecked = enabled;
        check.VerticalAlignment = VerticalAlignment.Center;
        var left = new StackPanel { Orientation = Orientation.Horizontal, Width = SettingsLayout.LabelWidth, Children = { check, UiHelp.Icon(ProviderList(filter)) } };
        if (Look.IsModern) combo.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(left, Dock.Left);
        this.Own(new DockPanel { Margin = new Thickness(0, 3, 0, 3), Children = { left, combo } });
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
        var panel = new StackPanel { IsVisible = false, Margin = new Thickness(0, Look.IsModern ? 10 : 0, 0, 0) };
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
            box.Follow(ItemsControl.ItemTemplateProperty, "ModelItem");
            Avalonia.Controls.Primitives.TextSearch.SetTextBinding(box, new Avalonia.Data.Binding("Id"));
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

        var key = new SecretBox { [ToolTip.TipProperty] = UiHelp.Tip(Strings.Get("Tip.Key")), Password = form.KeyFieldAtStart(info.Id) };   // the real key is never shown, only that one is stored
        var remove = new Button { Content = Strings.Get("ApiRemoveKey") };
        panel.Row(Strings.Get("ApiKey"), SettingsLayout.WithButton(key, remove), Strings.Get("Tip.Key"));
        var state = panel.Note("", indent: SettingsLayout.LabelWidth);
        void RefreshState() => state.Text = form.KeyState(info.Id, key.Password);
        RefreshState();
        key.PasswordChanged += (_, _) => RefreshState();
        remove.Click += (_, _) => { form.RemoveKey(info.Id); key.Clear(); RefreshState(); };

        // Ask the provider for its current models the first time a dropdown is opened (again after another key or endpoint).
        var loadedFor = "";
        async void LoadModels()
        {
            if (!ModelCatalog.CanList(info.Provider)) return;
            void Say(string text) { if (panel.IsVisible) modelStatus.Text = text; }   // not for a provider no longer shown
            var secret = form.KeyFor(info.Id, key.Password);
            if (secret.Length == 0 && info.Provider != ApiProvider.Custom) { Say(Strings.Get("ModelsNeedKey")); return; }
            var ep = new ApiEndpoint(info.Provider, endpoint.TextOf().Trim(), secret, "");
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
    public async Task<bool> TryApplyAsync(Window owner, Action show)
    {
        var missing = form.Apply(tEnabled.IsChecked == true, Pick(tProvider), xEnabled.IsChecked == true, Pick(xProvider),
            blocks.Select(b => new ApiForm.Access(b.Info, b.Endpoint.TextOf(), b.TModel?.Text, b.XModel?.Text, b.Key.Password)), longOnly.IsChecked == true);
        if (missing != null)
        {
            show(); Edit(missing);
            await JotterMessage.AskAsync(owner, Strings.Get("ApiNeedKey", ApiProviders.Get(missing).Name), Strings.Get("PageOnline"));
            return false;
        }
        return !form.NeedsConsent || await JotterMessage.AskAsync(owner, Strings.Get("ApiConfirm"), Strings.Get("PageOnline"), Ask.YesNo) == Answer.Yes;
    }
}
