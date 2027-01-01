using Jotter.Core;
using Jotter.Desktop;

namespace Jotter.Tests;

/// <summary>The settings dialog, the online services page and the Google Drive dialog without their windows.</summary>
[Collection(SecretStoreCollection.Name)]
public class SettingsFormTests
{
    /// <summary>A secret store for the tests that type a key: the program's own keeps none until a platform registers one.</summary>
    sealed class Plain : ISecretStore { public string Protect(string plain) => plain; public string Unprotect(string value) => value; }

    static void WithSecretStore(Action test)
    {
        var before = SecretStores.Current;
        SecretStores.Current = new Plain();
        try { test(); } finally { SecretStores.Current = before; }
    }

    static SettingsChoices Choices(Settings s) => new(
        s.UiLanguage, s.Theme, s.Colors, s.Look, s.CloseAction != "exit", s.CloseAction == "background", s.StartInTray, s.CloseWhileBusy,
        s.ConfirmDelete, s.NormalizeAudio, s.TrimSilence, s.DeclickAudio, s.DenoiseAudio, s.SkipSilence,
        s.BackupOriginals, s.OriginalsInDrive, s.BackupPrune, s.BackupPruneValue.ToString(), s.BackupPruneUnit,
        s.DeleteOld, s.DeleteOldValue.ToString(), s.DeleteOldUnit,
        s.SpeechLanguage, s.WhisperModel, s.WhisperDevice, s.RetranscribeStronger, s.UseLlm, s.CheckModelUpdates,
        s.CheckForUpdates, s.UpdateChannel, s.AutoUpdate, s.UpdatePopup,
        s.Microphone, s.RecordSampleRate, s.RecordBitRate);

    [Fact] public void The_dialog_works_on_a_copy()
    {
        var current = new Settings { Folder = "/notes", Theme = "light", IgnoredModelUpdates = ["a|1"] };
        current.Api.For("groq").KeyProtected = "stored";
        var form = new SettingsForm(current);
        form.Result.Folder = "/other"; form.Result.Api.For("groq").KeyProtected = ""; form.Result.Drive.Enabled = true; form.Result.IgnoredModelUpdates.Clear();
        Assert.Equal("/notes", current.Folder);
        Assert.Equal("stored", current.Api.For("groq").KeyProtected);
        Assert.False(current.Drive.Enabled);
        Assert.Single(current.IgnoredModelUpdates);
        Assert.Equal("light", form.Result.Theme);
    }

    [Theory]
    [InlineData(false, false, "exit")]
    [InlineData(false, true, "exit")]   // "keep working in the tray" is greyed out without the tray
    [InlineData(true, false, "tray")]
    [InlineData(true, true, "background")]
    public void The_two_tray_switches_are_one_setting(bool toTray, bool active, string closeAction)
    {
        var form = new SettingsForm(new Settings());
        form.Apply(Choices(form.Result) with { CloseToTray = toTray, TrayActive = active });
        Assert.Equal(closeAction, form.Result.CloseAction);
        var again = new SettingsForm(form.Result);
        Assert.Equal(toTray, again.CloseToTray);
        Assert.Equal(toTray && active, again.TrayActive);
    }

    [Fact] public async Task The_microphone_and_the_sound_of_recordings_are_kept()
    {
        var recorder = new FakeRecorder();
        var form = new SettingsForm(new Settings());
        Assert.Equal([("", Strings.Get("MicrophoneDefault", "USB microphone")), ("usb", "USB microphone")], await form.LoadMicrophonesAsync(recorder));
        form.Apply(Choices(form.Result) with { Microphone = "usb", RecordSampleRate = 48_000, RecordBitRate = 96_000 });
        Assert.Equal(("usb", "USB microphone", 48_000, 96_000), (form.Result.Microphone, form.Result.MicrophoneName, form.Result.RecordSampleRate, form.Result.RecordBitRate));

        // Not connected now: it stays chosen, and the list says so.
        recorder.All.Clear();
        var again = new SettingsForm(form.Result);
        Assert.Equal([("", Strings.Get("MicrophoneNone")), ("usb", Strings.Get("MicrophoneGone", "USB microphone"))], await again.LoadMicrophonesAsync(recorder));
        // Before the system has answered (or when OK comes first): the chosen one is there with its saved name.
        var early = new SettingsForm(form.Result);
        Assert.Equal([("", Strings.Get("MicrophoneDefaultOnly")), ("usb", "USB microphone")], early.SavedMicrophones);
        early.Apply(Choices(early.Result));
        Assert.Equal(("usb", "USB microphone"), (early.Result.Microphone, early.Result.MicrophoneName));
        again.Apply(Choices(again.Result));
        Assert.Equal(("usb", "USB microphone"), (again.Result.Microphone, again.Result.MicrophoneName));
        again.Apply(Choices(again.Result) with { Microphone = "" });
        Assert.Equal("", again.Result.MicrophoneName);
    }

    [Fact] public async Task A_slow_sound_driver_does_not_hold_up_the_settings()
    {
        var recorder = new FakeRecorder();
        recorder.Answers.Reset();
        var form = new SettingsForm(new Settings());
        var loading = form.LoadMicrophonesAsync(recorder);   // must return while the driver is still busy
        Assert.False(loading.IsCompleted);
        Assert.Equal([("", Strings.Get("MicrophoneDefaultOnly"))], form.SavedMicrophones);
        recorder.Answers.Set();
        Assert.Equal(2, (await loading).Length);
    }

    [Fact] public void Custom_is_only_offered_while_the_values_match_no_level()
    {
        Assert.Equal(["high", "medium", "low"], SettingsForm.SoundLevels("low").Select(l => l.Code));
        Assert.Equal("custom", SettingsForm.SoundLevels("custom").Last().Code);
        Assert.Equal(["44.1 kHz", "48 kHz"], SettingsForm.SampleRates.Select(r => r.Label).Order());
    }

    [Theory]
    [InlineData(" 30 ", true, 30)]
    [InlineData("0", false, 90)]
    [InlineData("-5", false, 90)]
    [InlineData("soon", false, 90)]
    [InlineData("", false, 90)]
    public void Old_backups_are_only_deleted_with_a_valid_period(string typed, bool prune, int value)
    {
        var form = new SettingsForm(new Settings());
        form.Apply(Choices(form.Result) with { BackupPrune = true, BackupPruneValue = typed, BackupPruneUnit = "weeks" });
        Assert.Equal(prune, form.Result.BackupPrune);
        Assert.Equal(value, form.Result.BackupPruneValue);
        Assert.Equal("weeks", form.Result.BackupPruneUnit);
    }

    [Fact] public void A_theme_with_its_colors_is_kept_and_an_unknown_one_opens_as_dark()
    {
        var own = AppColors.Stored("#8FC7FF", "#FFC46B", "#F1E6CF");
        var form = new SettingsForm(new Settings { Theme = "sepia" });
        Assert.Equal("dark", form.Result.Theme);
        form.Apply(Choices(form.Result) with { Theme = "custom", Colors = own });
        var again = new SettingsForm(form.Result).Result;
        Assert.Equal(("custom", own), (again.Theme, again.Colors));
        Assert.Equal(AppTheme.All, SettingsForm.Themes.Select(t => t.Code));
        Assert.DoesNotContain(SettingsForm.Themes, t => t.Label.StartsWith("Theme."));   // every theme has a name on screen
    }

    [Fact] public void Unchanged_controls_change_nothing()
    {
        var current = new Settings { Theme = "system", PrimaryColor = "#8FC7FF", SecondaryColor = "#FFC46B", BackgroundColor = "#F1E6CF", UiLanguage = "de", CloseAction = "background", StartInTray = true, WhisperModel = "small", WhisperDevice = "gpu", UseLlm = false, BackupPrune = true, BackupPruneValue = 3, BackupPruneUnit = "months", AutoUpdate = false, UpdateChannel = ReleaseChannels.Alpha, ConfirmDelete = false, TrimSilence = false, SkipSilence = true };
        var form = new SettingsForm(current);
        form.Apply(Choices(form.Result));
        var options = new System.Text.Json.JsonSerializerOptions();
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(new SettingsForm(current).Result, options), System.Text.Json.JsonSerializer.Serialize(form.Result, options));
    }

    [Fact] public void Options_of_a_switch_that_is_off_are_greyed_out()
    {
        Assert.Equal(new SettingsEnabled(false, false, false, false, false, false), SettingsForm.Enabled(false, true, false, false, false));
        var on = SettingsForm.Enabled(true, false, true, true, true);
        Assert.True(on.TrayOptions && on.CloseWhileBusy && on.UpdateOptions && on.BackupOptions && on.PruneOptions);
        Assert.False(SettingsForm.Enabled(true, true, true, true, true).CloseWhileBusy);   // only asked when the tray is inactive
        Assert.Equal(!VersionInfo.IsDebug, on.AutoUpdate);
    }

    [Theory]
    [InlineData(@"C:\Notes", @"C:\Notes")]
    [InlineData(@"C:\Users\Someone\Documents\Documents\Audio Notes", @"C:\…\Documents\Audio Notes")]
    [InlineData(@"C:\Users\Someone\A folder with a rather long name\Audio Notes", @"…\Audio Notes")]
    [InlineData("/home/someone/Documents/Recordings/Audio Notes", "/…/Recordings/Audio Notes")]
    [InlineData("/a-single-folder-name-that-is-longer-than-the-field/x", "/a-single-folder-name-that-is-longer-than-the-field/x")]
    public void A_long_folder_path_keeps_its_end(string path, string shown) => Assert.Equal(shown, SettingsForm.ShortPath(path));

    [Fact] public void Check_now_says_what_it_found()
    {
        var newer = new UpdateInfo { Tag = "v9.0.0", Version = "9.0.0" };
        Assert.Equal((Strings.Get("UpdateAvailable", "9.0.0"), false, newer), SettingsForm.UpdateStatus(new UpdateResult(newer, null)));
        Assert.Equal((Strings.Get("UpdateUpToDate"), false, null), SettingsForm.UpdateStatus(new UpdateResult(null, null)));
        var failed = SettingsForm.UpdateStatus(new UpdateResult(null, "offline"));
        Assert.True(failed.Failed);
        Assert.Contains("offline", failed.Text);
    }

    // ---- Online services ----

    static ApiForm.Access Access(string id, string key = "", string? endpoint = null, string? transcribe = null, string? text = null)
    {
        var info = ApiProviders.Get(id);
        return new(info, endpoint ?? info.DefaultUrl, info.Transcribes ? transcribe ?? info.TranscribeModel : null, info.Texts ? text ?? info.TextModel : null, key);
    }

    [Fact] public void A_chosen_provider_needs_a_key() => WithSecretStore(() =>
    {
        var form = new ApiForm(new ApiSettings());
        Assert.Equal("groq", form.Apply(true, "groq", false, "groq", [Access("groq")]));
        Assert.Null(form.Apply(false, "groq", false, "groq", [Access("groq")]));   // not used: no key needed
        Assert.Null(form.Apply(true, "custom", false, "groq", [Access("custom")]));   // an own server may not want one
        Assert.Null(form.Apply(true, "groq", true, "groq", [Access("groq", key: "typed")]));
        Assert.True(form.HasKey("groq"));
        Assert.Equal("typed", form.Result.For("groq").Key);
    });

    [Fact] public void The_stored_key_is_never_shown_and_stays_unless_another_one_is_typed() => WithSecretStore(() =>
    {
        var current = new ApiSettings { TranscribeEnabled = true, TranscribeProvider = "groq" };
        current.For("groq").Key = "stored";
        var form = new ApiForm(current);
        Assert.Equal(ApiForm.KeyPlaceholder, form.KeyFieldAtStart("groq"));
        Assert.Equal("", form.KeyFieldAtStart("openai"));
        Assert.Equal(Strings.Get("ApiKeySaved"), form.KeyState("groq", ApiForm.KeyPlaceholder));
        Assert.Equal(Strings.Get("ApiKeyPending"), form.KeyState("groq", "new one"));
        Assert.Equal(Strings.Get("ApiKeyNone"), form.KeyState("openai", ""));
        Assert.Equal("stored", form.KeyFor("groq", ApiForm.KeyPlaceholder));
        Assert.Equal("new one", form.KeyFor("groq", "new one"));

        Assert.Null(form.Apply(true, "groq", false, "groq", [Access("groq", key: ApiForm.KeyPlaceholder)]));
        Assert.Equal("stored", form.Result.For("groq").Key);
        Assert.Null(form.Apply(true, "groq", false, "groq", [Access("groq", key: "")]));
        Assert.Equal("stored", form.Result.For("groq").Key);
        form.RemoveKey("groq");
        Assert.Equal("groq", form.Apply(true, "groq", false, "groq", [Access("groq", key: "")]));
        Assert.Equal("stored", current.For("groq").Key);   // the copy was changed, not the settings in use
    });

    [Fact] public void Values_that_equal_the_default_are_not_stored()
    {
        var form = new ApiForm(new ApiSettings());
        var info = ApiProviders.Get("groq");
        form.Apply(false, "groq", false, "groq", [Access("groq", endpoint: " " + info.DefaultUrl + " ", transcribe: info.TranscribeModel, text: " my-model ")]);
        var saved = form.Result.For("groq");
        Assert.Equal("", saved.Endpoint);
        Assert.Equal("", saved.TranscribeModel);
        Assert.Equal("my-model", saved.TextModel);
    }

    [Fact] public void Sending_data_needs_a_yes_when_a_service_is_switched_on_or_changed()
    {
        var current = new ApiSettings { TranscribeEnabled = true, TranscribeProvider = "groq" };
        current.For("groq").KeyProtected = "k"; current.For("openai").KeyProtected = "k";
        ApiForm.Access[] access = [Access("groq"), Access("openai")];

        var same = new ApiForm(current);
        same.Apply(true, "groq", false, "groq", access);
        Assert.False(same.NeedsConsent);

        var other = new ApiForm(current);
        other.Apply(true, "openai", false, "groq", access);
        Assert.True(other.NeedsConsent);

        var more = new ApiForm(current);
        more.Apply(true, "groq", true, "groq", access);
        Assert.True(more.NeedsConsent);

        var off = new ApiForm(current);
        off.Apply(false, "groq", false, "groq", access);
        Assert.False(off.NeedsConsent);
    }

    [Fact] public void Only_long_recordings_online_needs_the_key_and_the_yes_like_all_of_them()
    {
        var form = new ApiForm(new ApiSettings());
        Assert.False(form.Result.LongOnly);   // off unless chosen
        Assert.Equal("groq", form.Apply(true, "groq", false, "groq", [Access("groq")], longOnly: true));
        Assert.Equal((true, true, true, false), (form.Result.LongOnly, form.Result.TranscribeEnabled, form.Result.SendsLongOnly, form.Result.TranscribesAll));

        var current = new ApiSettings { TranscribeProvider = "groq" };
        current.For("groq").KeyProtected = "k";
        var on = new ApiForm(current);
        Assert.Null(on.Apply(true, "groq", false, "groq", [Access("groq")], longOnly: true));
        Assert.True(on.NeedsConsent);

        var fewer = new ApiForm(new ApiSettings { TranscribeEnabled = true, TranscribeProvider = "groq" });   // all before, now only the long ones
        fewer.Apply(true, "groq", false, "groq", [Access("groq")], longOnly: true);
        Assert.False(fewer.NeedsConsent);
        Assert.False(fewer.Result.TranscribesAll);

        var off = new ApiForm(new ApiSettings());   // greyed out: the switch stays, sends nothing and needs no key
        Assert.Null(off.Apply(false, "groq", false, "groq", [Access("groq")], longOnly: true));
        Assert.Equal((true, false, false, false), (off.Result.LongOnly, off.Result.SendsLongOnly, off.Result.TranscribesAll, off.NeedsConsent));
    }

    [Theory, InlineData(true, false, true), InlineData(true, true, true), InlineData(false, true, true), InlineData(false, false, false)]
    public void Long_recordings_only_was_on_by_itself_before(bool longOnly, bool before, bool after)
    {
        var s = new Settings { Version = 7, Api = { LongOnly = longOnly, TranscribeEnabled = before } };
        Assert.True(s.Migrate());
        Assert.Equal((after, longOnly), (s.Api.TranscribeEnabled, s.Api.SendsLongOnly));
        s.Api.TranscribeEnabled = false;   // switched off now: it stays off
        Assert.False(s.Migrate());
        Assert.False(s.Api.TranscribeEnabled || s.Api.SendsLongOnly);
    }

    [Fact] public void The_note_at_the_greyed_local_AI_says_whether_it_stands_in()
    {
        Assert.Equal(Strings.Get("LocalAiStandsIn", "Groq"), ApiForm.LocalAiNote("groq", localAi: true, "ask"));
        Assert.Equal(Strings.Get("LocalAiNotUsed", "Groq"), ApiForm.LocalAiNote("groq", localAi: true, "never"));
        Assert.Equal(Strings.Get("LocalAiNotUsed", "Groq"), ApiForm.LocalAiNote("groq", localAi: false, "always"));
    }

    // ---- Google Drive ----

    static DriveForm Drive(DriveSettings current, string folder = "") => new(current, folder, _ => throw new InvalidOperationException("No browser in this test."));
    static DriveSettings SignedIn() => new() { RefreshTokenProtected = "token", TokenClientId = "my-client", ClientId = "my-client", ClientSecretProtected = "secret", FolderId = "folder", AccountHint = "someone" };

    [Fact] public void The_sync_times_are_two_lists_with_2_minutes_as_default()
    {
        var form = Drive(SignedIn());
        Assert.Equal((2, 2), (form.PollOpen, form.PollTray));
        Assert.Equal([1, 2, 5, 10, 0], form.PollOpenChoices.Select(c => c.Minutes));
        Assert.Equal([2, 5, 15, 30, 60, 0], form.PollTrayChoices.Select(c => c.Minutes));
        Assert.Equal(Strings.Get("DrivePollManual"), form.PollOpenChoices[^1].Text);
        Assert.Equal(Strings.Get("DrivePollOff"), form.PollTrayChoices[^1].Text);
        Assert.Equal(Strings.Get("DrivePollHour"), form.PollTrayChoices[4].Text);
        Assert.Equal(Strings.Get("DrivePollMinutes", 15), form.PollTrayChoices[2].Text);
        (form.PollOpen, form.PollTray) = (0, 30);
        Assert.Equal((0, 30), (form.Result.PollOpenMinutes, form.Result.PollTrayMinutes));
        form.PollOpen = 7;   // not on offer
        Assert.Equal(2, form.Result.PollOpenMinutes);
    }

    [Fact] public void The_look_at_Drive_by_the_clock_follows_the_window_and_the_settings()
    {
        var d = SignedIn(); d.Enabled = true;
        Assert.Equal((2, 2), (d.PollMinutesFor(windowOpen: true), d.PollMinutesFor(windowOpen: false)));
        (d.PollOpenMinutes, d.PollTrayMinutes) = (10, 0);
        Assert.Equal((10, 0), (d.PollMinutesFor(windowOpen: true), d.PollMinutesFor(windowOpen: false)));
        d.PollTrayMinutes = 1;   // only offered for the open window: a settings file edited by hand
        Assert.Equal(2, d.PollMinutesFor(windowOpen: false));
        d.Enabled = false;
        Assert.Equal(0, d.PollMinutesFor(windowOpen: true));
        // A settings file from before the option has the default.
        var old = System.Text.Json.JsonSerializer.Deserialize<DriveSettings>("{\"Enabled\":true}")!;
        Assert.Equal((2, 2), (old.PollOpenMinutes, old.PollTrayMinutes));
    }

    [Fact] public void The_account_line_says_who_is_signed_in()
    {
        Assert.Equal(Strings.Get("DriveNotSignedIn"), Drive(new DriveSettings()).StateText);
        var form = Drive(SignedIn());
        Assert.Equal(Strings.Get("DriveSignedIn", "someone"), form.StateText);
        Assert.Equal(Strings.Get("DriveSignInAgain"), form.SignInText);
        Assert.False(form.Expired);
        Assert.Equal(DriveForm.SecretPlaceholder, form.SecretFieldAtStart);
        Assert.True(form.AdvancedOpen);
        var expired = Drive(new DriveSettings { ReauthNeeded = true });
        Assert.True(expired.Expired);
        Assert.Equal(Strings.Get("DriveExpired"), expired.StateText);
    }

    [Fact] public void Drive_cannot_be_switched_on_without_a_sign_in_or_without_a_folder()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-driveform").FullName;
        try
        {
            Assert.Equal(Strings.Get("DriveIncomplete"), Drive(new DriveSettings(), dir).Accept("", "", enabled: true, out _));
            Assert.Null(Drive(new DriveSettings(), dir).Accept("", "", enabled: false, out _));
            Assert.Equal(Strings.Get("DriveNeedFolder"), Drive(SignedIn()).Accept("my-client", DriveForm.SecretPlaceholder, enabled: true, out _));
            var form = Drive(SignedIn(), dir);
            Assert.Null(form.Accept("my-client", DriveForm.SecretPlaceholder, enabled: true, out var warn));
            Assert.False(warn);
            Assert.True(form.Result.Usable);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact] public void Another_client_id_invalidates_the_sign_in()
    {
        var current = SignedIn();
        var form = Drive(current);
        Assert.Equal(Strings.Get("DriveIncomplete"), form.Accept(" other-client ", DriveForm.SecretPlaceholder, enabled: true, out _));
        Assert.False(form.Result.SignedIn);
        Assert.Equal("other-client", form.Result.ClientId);
        Assert.True(current.SignedIn);   // only the copy
    }

    [Fact] public void An_emptied_secret_goes_back_to_the_built_in_client()
    {
        var form = Drive(SignedIn());
        form.Accept("my-client", "", enabled: false, out _);
        Assert.Equal("", form.Result.ClientSecretProtected);
        var kept = Drive(SignedIn());
        kept.Accept("my-client", DriveForm.SecretPlaceholder, enabled: false, out _);
        Assert.Equal("secret", kept.Result.ClientSecretProtected);
    }

    [Fact] public void Switching_Drive_on_inside_a_Google_Drive_folder_warns_once()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Directory.CreateTempSubdirectory("jotter-driveform").FullName, "Google Drive", "Notes")).FullName;
        try
        {
            Drive(SignedIn(), dir).Accept("my-client", DriveForm.SecretPlaceholder, enabled: true, out var warn);
            Assert.True(warn);
            var already = SignedIn(); already.Enabled = true;
            Drive(already, dir).Accept("my-client", DriveForm.SecretPlaceholder, enabled: true, out warn);
            Assert.False(warn);
        }
        finally { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(dir)!)!, true); }
    }

    [Fact] public void A_client_file_from_Google_is_read_and_anything_else_refused()
    {
        Assert.Equal(("id-1", "secret-1", null), DriveForm.ReadClientFile("""{"installed":{"client_id":"id-1","client_secret":"secret-1"}}"""));
        Assert.Equal(Strings.Get("DriveBadJson"), DriveForm.ReadClientFile("""{"client_id":"id-1"}""").Error);
        Assert.Equal(Strings.Get("DriveBadJson"), DriveForm.ReadClientFile("not json").Error);
    }
}

/// <summary>Tests that register a secret store do not run next to each other: there is one store for the whole program.</summary>
[CollectionDefinition(Name)]
public class SecretStoreCollection { public const string Name = "Secret store"; 
    [Fact] public void The_key_help_covers_every_online_provider_in_order()
    {
        Assert.Equal(ApiProviders.All.Where(p => p.Provider != ApiProvider.Custom).Select(p => p.Id), ApiKeyHelp.Entries.Select(e => e.Id));
        foreach (var e in ApiKeyHelp.Entries)
        {
            Assert.StartsWith("https://" + e.Shown.Split('/')[0], e.Url);
            Assert.NotEqual("KeyHelp." + e.Id, e.Text);
            Assert.NotEmpty(e.Label);
        }
        Assert.Equal(["groq", "gemini"], ApiKeyHelp.Entries.Where(e => e.Free).Select(e => e.Id));
    }
}
