using System.Text.RegularExpressions;
using Jotter.Core;
using Jotter.Desktop;
using Jotter.Local;

namespace Jotter.Tests;

/// <summary>
/// What the main window does, without a window: the presenter with a view that only keeps what it is told, a computer without
/// sound or tray, and an audio folder and a data folder of the test's own. Runs on Windows and Linux alike.
/// </summary>
public class MainPresenterTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("jotter-presenter").FullName;
    readonly string folder, data;
    readonly TestUi ui = new();
    readonly FakeView view = new();
    readonly FakePlatform platform;
    readonly Settings settings;
    MainPresenter? started;

    const string Dentist = "2026-12-03 0505 - Dentist call";
    const string Milk = "2026-12-04 1830 - Buy milk";

    public MainPresenterTests()
    {
        folder = Directory.CreateDirectory(Path.Combine(root, "notes")).FullName;
        data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        platform = new FakePlatform(data);
        // An installation that is in use: folder chosen, first-start notice seen. Nothing here may ask the internet.
        settings = new Settings
        {
            Folder = folder, AlphaNoticeShown = true, CheckForUpdates = false, CheckModelUpdates = false, UseLlm = false,
            NormalizeAudio = false, TrimSilence = false, DeclickAudio = false, BackupOriginals = false, CloseAction = "exit",
        };
    }

    public void Dispose()
    {
        if (started is { } p) ui.Run(() => { p.Closed(); return Task.CompletedTask; });
        try { Directory.Delete(root, true); }
        // Windows reports a file that is still in use, or on its way out, as either of the two.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* something in the background still looks at the folder: the temp folder is cleaned up by the system */ }
    }

    MainPresenter Create()
    {
        var p = started = new MainPresenter(view, platform, ui, settings, data, drive);
        view.Presenter = p;
        p.Init();
        return p;
    }

    /// <summary>The app as it is after its start: window shown, folder listed, first run over.</summary>
    async Task<MainPresenter> StartAsync()
    {
        var p = Create();
        await p.LoadedAsync();
        return p;
    }

    string Note(string name, string? transcript = "Some words.", bool audio = true)
    {
        if (audio) File.WriteAllText(Path.Combine(folder, name + ".m4a"), "audio of " + name);
        if (transcript != null) File.WriteAllText(Path.Combine(folder, name + ".txt"), transcript);
        return name;
    }

    Func<DriveSettings, AudioEditHistory, DriveClient>? drive;
    Task<string> slowDrive = Task.FromResult("token");   // what a request to Drive waits for

    DriveClient? useDrive;                                // instead of the one that fails

    /// <summary>Drive is set up, but nothing is there: every sync begins, fails at its first request and is counted by the view.</summary>
    void WithDrive()
    {
        settings.Drive = new DriveSettings { Enabled = true, RefreshTokenProtected = "x", ClientId = "client", TokenClientId = "client", FolderId = "folder" };
        drive = (_, history) => useDrive ?? new DriveClient(ct => slowDrive, new HttpClient(new NoDrive())) { AudioHistory = history };
    }

    sealed class NoDrive : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("{}") });
    }

    /// <summary>What the user changed is brought to Drive by a sync of its own, which has ended when this returns.</summary>
    async Task SyncedAfter(int syncsBefore)
    {
        await TestUi.Until(() => view.DriveSyncs > syncsBefore && !view.DriveBusy, "a sync with Drive after the change");
    }

    string Text(string name) => File.ReadAllText(Path.Combine(folder, name + ".txt"));
    string[] Files() => Directory.GetFiles(folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();
    Settings Saved() => System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(data, "settings.json")))!;

    /// <summary>A model helper in this process that "hears" this text in every recording.</summary>
    static IHostLink Hears(string text, params (int, string)[] words) => new HostedModelTests.FakeHost((_, _, _) =>
        Task.FromResult(new HostMessage { Op = "result", Text = text, Model = nameof(SpeechModel.Small), Words = [.. words.Select(w => new TimedWord(w.Item1, w.Item2))] }));

    // ---- One run at a time ----

    /// <summary>
    /// The start of a run waits for the lengths that are being read. Under Windows, a click on the tray icon still arrives during
    /// that wait (Jotter.App.Tests shows it with the real icon): opening the window right then started a second run next to
    /// the first, and whichever ended first took the other's cancel token away ("Object reference not set...").
    /// </summary>
    [Fact] public void Opening_the_window_while_a_run_starts_does_not_start_a_second_one() => ui.Run(async () =>
    {
        settings.AutoTranscribe = true; settings.StartInTray = true; settings.CloseAction = "tray";
        WithDrive();
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        slowDrive = gate.Task;
        Note("2026-12-05 0711 - Length read at the start");   // a name of its own: lengths are remembered for the whole test run
        var p = Create();
        var window = Thread.CurrentThread;
        bool reading = false, opened = false;
        platform.Player.Reading = () =>
        {
            platform.Player.Reading = null;
            Volatile.Write(ref reading, true);
            for (var waits = 0; waits < 10; Thread.Sleep(20)) waits = window.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? waits + 1 : 0;
            SynchronizationContext.SetSynchronizationContext(ui);   // the window's thread stands still: this is what it would do meanwhile
            try { p.ShowFromTray(); opened = true; } finally { SynchronizationContext.SetSynchronizationContext(null); }
        };
        // The notice comes between the list and the run. On a busy machine the reading may not have begun by then, and the run would
        // end it before it does: wait for it. Not with Sleep, which counts as standing still.
        settings.AlphaNoticeShown = false;
        view.Answer = _ =>
        {
            for (var since = Environment.TickCount64; !Volatile.Read(ref reading) && Environment.TickCount64 - since < 10_000;) Thread.Yield();
            return Answer.Ok;
        };
        var start = p.LoadedAsync();
        Assert.True(reading, "The length is read as soon as the list is there");
        Assert.True(opened, "A second run started: it waits for the same length as the first");
        Assert.Equal(1, view.DriveSyncs);
        gate.SetResult("token");
        await start;
        Assert.False(view.DriveBusy);
        Assert.DoesNotContain(view.Strip, s => s.StartsWith("problem"));
    });

    // ---- Recording ----

    /// <summary>The timer of the level display; the player has one with the same interval, made before it.</summary>
    TestTimer LevelTimer => ui.Timers.Last(t => t.Interval == TimeSpan.FromMilliseconds(RecordingSession.LevelMs));

    [Fact] public void A_recording_becomes_a_new_note_that_is_open() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        p.PlayPause();
        await p.StartRecordingAsync();
        Assert.False(view.Playing);
        Assert.Equal(RecordingState.Running, view.Recording!.State);
        Assert.Null(view.Recording.Warning);
        Assert.True(platform.Mic.Awake);
        Assert.Contains(Strings.Get("Recording"), platform.Tray.Tooltip);
        var mic = Assert.Single(platform.Mic.Opened);
        Assert.Equal(("", 44_100), (mic.Id, mic.SampleRate));
        mic.Hear(12);
        LevelTimer.Fire();
        Assert.Equal("00:12", view.Level.Time);
        Assert.Equal(120, view.Level.Levels.Length);
        Assert.Equal([Dentist + ".m4a", Dentist + ".txt"], Files());   // nothing in the audio folder while it runs
        p.TogglePauseRecording();
        Assert.Equal(RecordingState.Paused, view.Recording.State);
        mic.Hear(5);
        p.TogglePauseRecording();
        LevelTimer.Fire();
        Assert.Equal("00:12", view.Level.Time);

        await p.StopRecordingAsync();
        await TestUi.Until(() => view.Recording == null, "the recording page closes");
        var name = view.Notes[0];
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d{4}$", name);
        Assert.Equal(name, view.SelectedNote);
        Assert.Equal("12.0 s at 128000", File.ReadAllText(Path.Combine(folder, name + ".m4a")));
        Assert.False(platform.Mic.Awake);
        Assert.True(mic.Disposed);
        Assert.False(LevelTimer.IsEnabled);
        Assert.Empty(view.Asked);
    });

    /// <summary>A Drive folder without files, where nothing can be put.</summary>
    sealed class EmptyDrive(Func<string, Task> before) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            await before(r.RequestUri!.ToString());
            return new HttpResponseMessage(r.Method == HttpMethod.Get ? System.Net.HttpStatusCode.OK : System.Net.HttpStatusCode.NotFound)
                { Content = new StringContent("""{"id":"folder","name":"Jotter","files":[],"changes":[],"startPageToken":"1","newStartPageToken":"1"}""") };
        }
    }

    [Fact] public void A_recording_saved_while_a_sync_ends_goes_to_Drive_with_one_more_sync() => ui.Run(async () =>
    {
        WithDrive();
        var p = await StartAsync();
        var gate = new TaskCompletionSource();
        var reached = false;
        // After the sync has looked at the folder here, it asks Drive for the shared settings.
        var http = new HttpClient(new EmptyDrive(url =>
        {
            if (!url.Contains("/files/folder")) return Task.CompletedTask;
            reached = true;
            return gate.Task;
        }));
        useDrive = new DriveClient(_ => Task.FromResult("token"), http);
        await p.StartRecordingAsync();
        platform.Mic.Opened.Single().Hear(3);
        var before = view.DriveSyncs;
        var sync = p.ScanAndProcessAsync();
        await TestUi.Until(() => reached, "the sync to come to the shared settings");
        await p.StopRecordingAsync();
        await TestUi.Until(() => view.Recording == null, "saved");
        gate.SetResult();
        await sync;
        Assert.Equal(before + 2, view.DriveSyncs);
    });

    /// <summary>A Drive folder that takes what a sync brings, and notes the names in the order in which they came.</summary>
    sealed class TakingDrive : HttpMessageHandler
    {
        readonly Dictionary<string, System.Text.Json.Nodes.JsonObject> files = new();
        readonly Dictionary<string, (string? Id, System.Text.Json.Nodes.JsonObject Meta)> sessions = new();
        readonly List<string> uploaded = new();
        /// <summary>Another device opened this note.</summary>
        public void MarkRead(string name)
        {
            lock (files)
            {
                foreach (var f in files.Values.Where(f => Path.GetFileNameWithoutExtension((string)f["name"]!) == name))
                {
                    if (f["properties"] is not System.Text.Json.Nodes.JsonObject have) f["properties"] = have = new();
                    have[ReadMarks.Key] = ReadMarks.Value;
                }
                changed = true;
            }
        }
        /// <summary>The phone puts a file up; <paramref name="audioMark"/> is what it did to the audio (letters), null for nothing.</summary>
        public void PutByPhone(string name, string content, string? audioMark = null)
        {
            var data = System.Text.Encoding.UTF8.GetBytes(content);
            var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
            lock (files)
            {
                var id = "phone" + (files.Count + 1);
                var file = new System.Text.Json.Nodes.JsonObject
                {
                    ["id"] = id, ["name"] = name, ["size"] = data.Length.ToString(), ["sha256Checksum"] = sha.ToLowerInvariant(),
                    ["md5Checksum"] = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(data)).ToLowerInvariant(),
                    ["createdTime"] = "2026-12-25T10:00:00Z", ["modifiedTime"] = "2026-12-25T10:00:00Z",
                };
                if (audioMark != null) file["properties"] = new System.Text.Json.Nodes.JsonObject { [AudioEditHistory.Property] = audioMark + ":" + sha };
                files[id] = file; contents[id] = data;
                changed = true;
            }
        }
        readonly Dictionary<string, byte[]> contents = new();
        public void Rename(string name, string to) { lock (files) { files.Values.Single(f => (string)f["name"]! == name)["name"] = to; changed = true; } }
        /// <summary>What Drive has under this name now.</summary>
        public string Content(string name) { lock (files) return System.Text.Encoding.UTF8.GetString(contents[files.Single(f => (string)f.Value["name"]! == name).Key]); }

        bool changed;   // told once by the feed of changes

        public string[] Uploaded { get { lock (files) return uploaded.ToArray(); } }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var url = r.RequestUri!;
            var body = r.Content == null ? [] : await r.Content.ReadAsByteArrayAsync(ct);
            lock (files)
            {
                var id = url.AbsolutePath.Split('/')[^1];
                if (r.Method == HttpMethod.Get)
                {
                    if (url.Query.Contains("alt=media")) return new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(contents[id]) };
                    if (files.TryGetValue(id, out var one)) return Json(one.ToJsonString());
                    var news = "";
                    if (changed && url.AbsolutePath.EndsWith("/changes")) { changed = false; news = """{"fileId":"x"}"""; }
                    return Json($$"""{"id":"folder","name":"Jotter","files":[{{string.Join(",", files.Values.Select(f => f.ToJsonString()))}}],"changes":[{{news}}],"startPageToken":"1","newStartPageToken":"1"}""");
                }
                if (r.Method == HttpMethod.Put && sessions.Remove(url.ToString(), out var session))
                {
                    var file = session.Id != null ? files[session.Id] : session.Meta;
                    if (session.Id != null && session.Meta["properties"] is { } changed) file["properties"] = changed.DeepClone();
                    file["id"] ??= "file" + (files.Count + 1);
                    file["size"] = body.Length.ToString();
                    file["md5Checksum"] = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(body)).ToLowerInvariant();
                    file["sha256Checksum"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(body)).ToLowerInvariant();
                    file["createdTime"] ??= "2026-12-25T10:00:00Z";
                    file["modifiedTime"] = DateTime.UtcNow.ToString("o");
                    files[(string)file["id"]!] = file; contents[(string)file["id"]!] = body;
                    uploaded.Add((string)file["name"]!);
                    return Json(file.ToJsonString());
                }
                var meta = body.Length > 0 ? System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject() : new();
                if (url.AbsolutePath.Contains("/upload/"))
                {
                    var address = "https://upload.test/session/" + (sessions.Count + uploaded.Count + 1);
                    sessions[address] = (files.ContainsKey(id) ? id : null, meta);
                    var started = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("") };
                    started.Headers.Location = new Uri(address);
                    return started;
                }
                if (!files.TryGetValue(id, out var known)) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("{}") };
                if (meta["trashed"]?.GetValue<bool>() == true) files.Remove(id);
                foreach (var (key, value) in meta.ToList())
                {
                    if (key == "properties" && known["properties"] is System.Text.Json.Nodes.JsonObject have && value is System.Text.Json.Nodes.JsonObject more)
                        foreach (var (k, v) in more.ToList()) { if (v == null) have.Remove(k); else have[k] = v.DeepClone(); }
                    else if (key != "trashed") known[key] = value?.DeepClone();
                }
                return Json(known.ToJsonString());
            }
            static HttpResponseMessage Json(string text) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(text) };
        }
    }

    static readonly Regex Unfinished = new(@"^(Recording \d|\d{4}-\d\d-\d\d \d{4})\.m4a$");

    /// <summary>Auto-transcribe is on, Drive takes everything, and the model helper answers when the test lets it.</summary>
    (TakingDrive Drive, TaskCompletionSource Heard) WithDriveAndSlowHelper()
    {
        WithDrive();
        var taking = new TakingDrive();
        var http = new HttpClient(taking);
        drive = (_, history) => new DriveClient(_ => Task.FromResult("token"), http) { AudioHistory = history };
        settings.AutoTranscribe = true;
        var heard = new TaskCompletionSource();
        var texts = 0;
        platform.Helper = () => new HostedModelTests.FakeHost(async (_, _, _) =>
        {
            await heard.Task;
            return new HostMessage { Op = "result", Text = Interlocked.Increment(ref texts) == 1 ? "Call the dentist tomorrow morning." : "Buy milk on the way home.", Model = nameof(SpeechModel.Small) };
        });
        var first = Path.Combine(folder, "Recording 7.m4a");
        File.WriteAllText(first, "audio");
        File.SetLastWriteTime(first, new DateTime(2026, 12, 3, 5, 5, 0));
        return (taking, heard);
    }

    [Fact] public void A_recording_saved_during_a_run_goes_to_Drive_only_when_it_is_finished() => ui.Run(async () =>
    {
        var (taking, heard) = WithDriveAndSlowHelper();
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress"), "the run transcribes");
        await p.StartRecordingAsync();
        platform.Mic.Opened.Single().Hear(3);
        await p.StopRecordingAsync();
        await TestUi.Until(() => view.Recording == null, "saved");
        Assert.Equal(2, Files().Length);
        heard.SetResult();
        await run;
        // Its own run follows at once, without waiting for the folder to be quiet.
        await TestUi.Until(() => taking.Uploaded.Length == 4 && !view.DriveBusy, "both notes are on Drive");
        Assert.DoesNotContain(taking.Uploaded, name => Unfinished.IsMatch(name));
        Assert.Equal(Files(), taking.Uploaded.Order(StringComparer.Ordinal));
        Assert.Contains(Files(), name => name.EndsWith("Buy milk on the way home.m4a"));
    });

    [Fact] public void A_recording_that_comes_in_during_a_run_waits_for_the_next_run_before_it_goes_to_Drive() => ui.Run(async () =>
    {
        var (taking, heard) = WithDriveAndSlowHelper();
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress"), "the run transcribes");
        File.WriteAllText(Path.Combine(folder, "Recording 8.m4a"), "more audio");
        heard.SetResult();
        await run;
        await TestUi.Until(() => !view.DriveBusy && view.Strip[^1] == "done", "the run is over");
        Assert.Equal(2, taking.Uploaded.Length);   // the finished note; the new recording is not there as recorded
        Assert.DoesNotContain("Recording 8.m4a", taking.Uploaded);
        Assert.Contains("Recording 8.m4a", Files());

        var quiet = ui.Timer(TimeSpan.FromSeconds(15));
        Assert.True(quiet.IsEnabled);   // the run that takes it up is on its way
        quiet.Fire();
        await TestUi.Until(() => taking.Uploaded.Length == 4 && !view.DriveBusy, "both notes are on Drive");
        Assert.DoesNotContain(taking.Uploaded, name => Unfinished.IsMatch(name));
        Assert.Equal(Files(), taking.Uploaded.Order(StringComparer.Ordinal));
    });

    [Fact] public void A_recording_left_for_a_run_that_does_not_come_goes_to_Drive_as_it_is() => ui.Run(async () =>
    {
        var (taking, heard) = WithDriveAndSlowHelper();
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress"), "the run transcribes");
        File.WriteAllText(Path.Combine(folder, "Recording 8.m4a"), "more audio");
        heard.SetResult();
        await run;
        await TestUi.Until(() => !view.DriveBusy && view.Strip[^1] == "done", "the run is over");
        Assert.DoesNotContain("Recording 8.m4a", taking.Uploaded);

        p.TogglePause();   // Auto-transcribe off: nothing transcribes it now
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();
        await TestUi.Until(() => taking.Uploaded.Contains("Recording 8.m4a") && !view.DriveBusy, "the recording is on Drive as recorded");
        Assert.Contains("Recording 8.m4a", Files());
    });

    [Fact] public void After_Cancel_a_recording_that_came_in_meanwhile_goes_to_Drive_as_it_is() => ui.Run(async () =>
    {
        var (taking, _) = WithDriveAndSlowHelper();
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress") && view.StripCancellable, "the run transcribes and can be cancelled");
        File.WriteAllText(Path.Combine(folder, "Recording 8.m4a"), "more audio");
        p.Cancel();
        await run;
        await TestUi.Until(() => taking.Uploaded.Length == 2 && !view.DriveBusy, "both recordings are on Drive");
        Assert.Equal(["Recording 7.m4a", "Recording 8.m4a"], taking.Uploaded.Order(StringComparer.Ordinal));
    });

    [Fact] public void A_second_click_does_not_start_a_second_recording() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await Task.WhenAll(p.StartRecordingAsync(), p.StartRecordingAsync());
        await p.StartRecordingAsync();
        Assert.Single(platform.Mic.Opened);
        await p.StopRecordingAsync();
    });

    [Fact] public void The_bin_asks_and_then_leaves_nothing() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await p.StartRecordingAsync();
        platform.Mic.Opened[0].Hear(3);
        view.Confirm = (false, false);
        await p.DiscardRecordingAsync();
        Assert.Equal([Strings.Get("DiscardRecording")], view.Confirmed);
        Assert.NotNull(view.Recording);
        view.Confirm = (true, false);
        await p.DiscardRecordingAsync();
        Assert.Null(view.Recording);
        Assert.Empty(Files());
        Assert.Empty(Directory.GetFiles(Path.Combine(data, "recording")));
    });

    [Fact] public void A_microphone_that_is_unplugged_ends_the_recording_and_saves_it() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await p.StartRecordingAsync();
        platform.Mic.Opened[0].Hear(3);
        platform.Mic.Opened[0].Unplug();
        await TestUi.Until(() => view.Asked.Count > 0, "Jotter says why the recording ended");
        Assert.Equal([Strings.Get("RecordEndedMicrophone")], view.Asked);
        Assert.Null(view.Recording);
        Assert.Equal("3.0 s at 128000", File.ReadAllText(Path.Combine(folder, Assert.Single(Files()))));
    });

    [Fact] public void Without_a_microphone_Jotter_says_so() => ui.Run(async () =>
    {
        platform.Mic.All.Clear();
        var p = await StartAsync();
        await p.StartRecordingAsync();
        Assert.Equal([Strings.Get("RecordFailed")], view.Asked);
        Assert.Null(view.Recording);
        Assert.False(platform.Mic.Awake);
    });

    [Fact] public void The_record_button_is_there_only_while_a_microphone_is_connected() => ui.Run(async () =>
    {
        platform.Mic.All.Clear();
        await StartAsync();
        await TestUi.Until(() => !view.RecordButton, "no button without a microphone");
        platform.Mic.Connect(new Microphone("usb", "USB microphone"));
        await TestUi.Until(() => view.RecordButton, "the button comes with the microphone");
        platform.Mic.Connect(new("usb", "USB microphone"), new("built-in", "Built-in"));
        platform.Mic.Connect(new Microphone("built-in", "Built-in"));
        await Task.Delay(100);
        Assert.True(view.RecordButton);   // another one is still there
        platform.Mic.Connect();
        await TestUi.Until(() => !view.RecordButton, "the button goes with the last microphone");
        Assert.Empty(view.Asked);
    });

    [Fact] public void The_record_button_stays_when_the_system_does_not_say_whether_there_is_a_microphone() => ui.Run(async () =>
    {
        await StartAsync();
        await TestUi.Until(() => platform.Mic.Watchers.Count == 1, "Jotter watches for microphones");
        platform.Mic.Silent = true;
        platform.Mic.Connect();
        await Task.Delay(100);
        Assert.True(view.RecordButton);
    });

    [Fact] public void Unplugging_the_only_microphone_while_recording_saves_the_recording_and_then_there_is_no_button() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await TestUi.Until(() => platform.Mic.Watchers.Count == 1, "Jotter watches for microphones");
        await p.StartRecordingAsync();
        platform.Mic.Opened[0].Hear(3);
        platform.Mic.Connect();   // Windows reports the device before the recording ends
        await TestUi.Until(() => !view.RecordButton, "the button is gone");
        Assert.Equal(RecordingState.Running, view.Recording!.State);   // its page stays, with the buttons to end it
        platform.Mic.Opened[0].Unplug();
        await TestUi.Until(() => view.Asked.Count > 0, "Jotter says why the recording ended");
        Assert.Equal([Strings.Get("RecordEndedMicrophone")], view.Asked);
        Assert.Equal("3.0 s at 128000", File.ReadAllText(Path.Combine(folder, Assert.Single(Files()))));
        Assert.False(view.RecordButton);
    });

    [Fact] public void A_closed_window_no_longer_watches_for_microphones() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await TestUi.Until(() => platform.Mic.Watchers.Count == 1, "Jotter watches for microphones");
        p.Closed();
        await TestUi.Until(() => platform.Mic.Watchers.Count == 0, "the watch ends");
    });

    [Fact] public void The_chosen_microphone_and_quality_are_used_and_a_missing_one_is_replaced_visibly() => ui.Run(async () =>
    {
        settings.Microphone = "usb"; settings.MicrophoneName = "USB microphone"; settings.RecordSampleRate = 48_000; settings.RecordBitRate = 192_000;
        var p = await StartAsync();
        await p.StartRecordingAsync();
        Assert.Equal(("usb", 48_000), (platform.Mic.Opened[0].Id, platform.Mic.Opened[0].SampleRate));
        platform.Mic.Opened[0].Hear(1);
        await p.StopRecordingAsync();
        await TestUi.Until(() => view.Recording == null, "saved");
        Assert.Equal("1.0 s at 192000", File.ReadAllText(Path.Combine(folder, Assert.Single(Files()))));

        platform.Mic.All = [new("built-in", "Built-in")];
        await p.StartRecordingAsync();
        Assert.Equal("", platform.Mic.Opened[1].Id);
        Assert.Equal(Strings.Get("MicrophoneMissing", "USB microphone"), view.Recording!.Warning);
        platform.Mic.Opened[1].Hear(11, 0);
        LevelTimer.Fire();
        Assert.Equal(Strings.Get("NoSound"), view.Recording.Warning);
        await p.StopRecordingAsync();
    });

    [Fact] public void Closing_Jotter_saves_a_running_recording_first() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await p.StartRecordingAsync();
        platform.Mic.Opened[0].Hear(2);
        Assert.True(await p.ClosingAsync());
        Assert.Equal("2.0 s at 128000", File.ReadAllText(Path.Combine(folder, Assert.Single(Files()))));
    });

    [Fact] public void The_installer_ends_Jotter_with_the_recording_saved() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await p.StartRecordingAsync();
        platform.Mic.Opened[0].Hear(2);
        await p.QuitAsync();
        Assert.True(view.Closed);
        Assert.Single(Files());
    });

    [Fact] public void In_the_tray_the_recording_goes_on() => ui.Run(async () =>
    {
        settings.CloseAction = "tray";
        var p = await StartAsync();
        await p.StartRecordingAsync();
        Assert.False(await p.ClosingAsync());
        Assert.False(view.IsVisible);
        Assert.Equal([Strings.Get("TrayHintRecording")], platform.Tray.Hints);
        Assert.False(platform.Mic.Opened[0].Disposed);
        platform.Mic.Opened[0].Hear(2);
        await p.StopRecordingAsync();
        Assert.Single(Files());
    });

    [Fact] public void A_recording_that_a_crash_cut_off_is_saved_at_the_next_start() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await p.StartRecordingAsync();
        platform.Mic.Opened[0].Hear(5);
        p.Closed();   // the window is gone without a word: only the file was closed
        Assert.Empty(Files());
        await StartAsync();
        await TestUi.Until(() => view.Asked.Count > 0, "Jotter tells about the recovered recording");
        var name = Path.GetFileNameWithoutExtension(Assert.Single(Files()));
        Assert.Equal([Strings.Get("RecordRecovered", name)], view.Asked);
        Assert.Contains(name, view.Notes);
    });

    [Fact] public void A_recording_that_cannot_be_saved_is_kept() => ui.Run(async () =>
    {
        var p = await StartAsync();
        await p.StartRecordingAsync();
        platform.Mic.Opened[0].Hear(2);
        Directory.Move(folder, folder + "-away");
        await p.StopRecordingAsync();
        await TestUi.Until(() => view.Asked.Count > 0, "Jotter says that it could not be saved");
        Assert.Null(view.Recording);
        Assert.Single(Directory.GetFiles(Path.Combine(data, "recording"), "*.wav"));
        Directory.Move(folder + "-away", folder);
        await StartAsync();
        await TestUi.Until(() => Files().Length == 1, "it is saved at the next start");
    });

    [Fact] public void Without_a_folder_the_record_button_asks_for_one() => ui.Run(async () =>
    {
        settings.Folder = "";
        var p = await StartAsync();
        view.PickedFolder = folder;
        await p.StartRecordingAsync();
        Assert.Equal(folder, settings.Folder);
        Assert.Empty(platform.Mic.Opened);
        await p.StartRecordingAsync();
        Assert.Single(platform.Mic.Opened);
        await p.StopRecordingAsync();
    });

    // ---- The list and the open note ----

    [Fact] public void The_notes_of_the_folder_are_listed_newest_first() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        await StartAsync();
        Assert.Equal([Milk, Dentist], view.Notes);
        Assert.Equal(2, view.Header.Count);
        Assert.Equal(folder, view.Header.Folder);
        Assert.Null(view.SelectedNote);
        Assert.False(view.NoteOpen);
    });

    [Fact] public void Without_a_folder_nothing_is_listed_and_the_status_says_so() => ui.Run(async () =>
    {
        settings.Folder = "";
        await StartAsync();
        Assert.Empty(view.Notes);
        Assert.Null(view.Header.Folder);
        Assert.Equal(Strings.Get("FolderNotSet"), view.Header.Status);
    });

    [Fact] public void Choosing_a_note_shows_its_title_transcript_and_length() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentist tomorrow.");
        platform.Player.Length = TimeSpan.FromSeconds(75);
        await StartAsync();
        view.SelectedNote = Dentist;
        Assert.True(view.NoteOpen);
        Assert.Equal("Dentist call", view.TitleText);
        Assert.Equal("Call the dentist tomorrow.", view.TranscriptText);
        Assert.Equal("2026-12-03  ·  05:05  ·  1:15", view.MetaText);
        Assert.Equal(TimeSpan.FromSeconds(75), view.Total);
        Assert.True(view.CanPlay && view.CanSkip && view.CanDelete && view.CanInfo && view.CanRetranscribe);
        // The outline of the recording is measured in the background.
        await TestUi.Until(() => view.WavePeaks != null, "the waveform is shown");
        Assert.NotNull(view.AudioActions);
    });

    [Fact] public void A_transcript_without_a_recording_can_be_read_but_not_played() => ui.Run(async () =>
    {
        Note(Dentist, "Only the text is left.", audio: false);
        await StartAsync();
        view.SelectedNote = Dentist;
        Assert.Equal("Only the text is left.", view.TranscriptText);
        Assert.Equal(Strings.Get("TranscriptOnly"), view.MetaText);
        Assert.False(view.CanPlay || view.CanSkip);
        Assert.True(view.CanRetranscribe);
    });

    [Fact] public void An_edited_transcript_is_saved_by_Save_changes_and_not_by_itself() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentis."); Note(Milk, "Buy milk.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        Assert.False(view.TranscriptSaveVisible);   // showing a transcript is no edit
        view.Type("Call the dentist.");
        Assert.True(view.TranscriptSaveVisible);
        Assert.False(view.TitleSaveVisible);
        Assert.Equal("Call the dentis.", Text(Dentist));
        Assert.True(p.SaveTranscript());
        Assert.Equal("Call the dentist.", Text(Dentist));
        Assert.False(view.TranscriptSaveVisible);
        view.SelectedNote = Milk;   // nothing open any more: no question
        await Task.Yield();
        Assert.Empty(view.DiscardAsked);
        Assert.Equal("Buy milk.", view.TranscriptText);
        Assert.Equal("Buy milk.", Text(Milk));
    });

    [Fact] public void Choosing_another_note_asks_before_unsaved_edits_are_lost() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentis."); Note(Milk, "Buy milk.");
        await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        view.SelectedNote = Milk;
        Assert.Equal(Dentist, view.SelectedNote);   // stays until the question is answered
        await Task.Yield();   // the question comes after the click
        Assert.Equal([Strings.Get("DiscardTranscript")], view.DiscardAsked);
        Assert.Equal(Dentist, view.SelectedNote);   // "Keep editing"
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.Equal(1, view.TranscriptFocused);

        view.TitleText = "Dentist on Monday";
        view.Discard = true;
        view.SelectedNote = Milk;
        await Task.Yield();
        Assert.Equal(Strings.Get("DiscardEdits"), view.DiscardAsked[^1]);   // title and transcript
        Assert.Equal(Milk, view.SelectedNote);
        Assert.Equal("Buy milk.", view.TranscriptText);
        Assert.Equal("Call the dentis.", Text(Dentist));   // discarded, not saved
        Assert.Equal(4, Files().Length);                   // and not renamed
        Assert.False(view.TranscriptSaveVisible || view.TitleSaveVisible);

        view.TitleText = "Milk and bread";   // only the title
        view.Discard = false;
        view.SelectedNote = Dentist;
        await Task.Yield();
        Assert.Equal(Strings.Get("DiscardTitle"), view.DiscardAsked[^1]);
        Assert.Equal(Milk, view.SelectedNote);
        Assert.Equal(1, view.TitleFocused);
    });

    [Fact] public void A_look_at_the_folder_leaves_unsaved_edits_alone() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentis.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        view.TitleText = "Dentist on Monday";
        Note(Milk);   // arrives from outside: the list is built anew
        await p.ScanAndProcessAsync();
        Assert.Equal(2, view.Notes.Count);
        Assert.Empty(view.DiscardAsked);
        Assert.Equal(Dentist, view.SelectedNote);
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.Equal("Dentist on Monday", view.TitleText);
        Assert.True(view.TranscriptSaveVisible && view.TitleSaveVisible);
    });

    /// <summary>What a run or a sync does to a note from outside the page: its files get another title.</summary>
    void RenameOutside(string old, string name)
    {
        foreach (var ext in new[] { ".m4a", ".txt" })
            if (File.Exists(Path.Combine(folder, old + ext))) File.Move(Path.Combine(folder, old + ext), Path.Combine(folder, name + ext));
    }

    [Fact] public void Unsaved_edits_go_with_a_note_that_is_renamed_meanwhile() => ui.Run(async () =>
    {
        const string renamed = "2026-12-03 0505 - Dentist on Monday";
        Note(Dentist, "Call the dentis."); Note(Milk, "Buy milk.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        RenameOutside(Dentist, renamed);   // another device gave it a new title, and a sync brought it
        await p.ScanAndProcessAsync();
        Assert.Empty(view.DiscardAsked);
        Assert.Equal(renamed, view.SelectedNote);
        Assert.Equal("Dentist on Monday", view.TitleText);
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.True(view.TranscriptSaveVisible);
        Assert.False(view.TitleSaveVisible);
        Assert.True(p.SaveTranscriptEdit());   // used to fail: the page still held the name that was gone
        Assert.Equal("Call the dentist.", Text(renamed));
        Assert.False(view.TranscriptSaveVisible);
        Assert.Equal([renamed + ".m4a", renamed + ".txt", Milk + ".m4a", Milk + ".txt"], Files());
    });

    [Fact] public void A_typed_title_stays_when_the_note_is_named_meanwhile() => ui.Run(async () =>
    {
        const string untitled = "2026-12-05 0910", named = "2026-12-05 0910 - Garden hose";
        Note(untitled, transcript: null);
        Note(Milk, "Buy milk.");
        settings.AutoTranscribe = false;   // the recording waits; its name comes from "another device" below
        var p = await StartAsync();
        view.SelectedNote = untitled;
        view.TitleText = "Hose for the garden";
        Assert.True(view.TitleSaveVisible);
        RenameOutside(untitled, named);
        File.WriteAllText(Path.Combine(folder, named + ".txt"), "Buy a garden hose.");
        await p.ScanAndProcessAsync();
        Assert.Empty(view.DiscardAsked);
        Assert.Equal(named, view.SelectedNote);
        Assert.Equal("Hose for the garden", view.TitleText);   // still the edit, and still to be saved
        Assert.True(view.TitleSaveVisible);
        Assert.Equal("Buy a garden hose.", view.TranscriptText);   // nothing was typed there: the new transcript shows
        await p.CommitRenameAsync();
        Assert.Equal("2026-12-05 0910 - Hose for the garden", view.SelectedNote);
        Assert.Equal("Buy a garden hose.", Text("2026-12-05 0910 - Hose for the garden"));
    });

    [Fact] public void The_open_note_stays_open_when_it_is_renamed_meanwhile() => ui.Run(async () =>
    {
        const string renamed = "2026-12-03 0505 - Dentist on Monday";
        Note(Dentist, "Call the dentist."); Note(Milk, "Buy milk.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        RenameOutside(Dentist, renamed);
        await p.ScanAndProcessAsync();
        Assert.Equal(renamed, view.SelectedNote);   // used to close: the list had no note of the old name to choose again
        Assert.Equal("Dentist on Monday", view.TitleText);
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.False(view.TranscriptSaveVisible || view.TitleSaveVisible);
    });

    [Fact] public void Edits_of_a_note_that_is_gone_do_not_move_to_another_note() => ui.Run(async () =>
    {
        // Two notes of the same minute and counter appear where the open one was: nothing says which one it became.
        Note(Dentist, "Call the dentis.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        RenameOutside(Dentist, "2026-12-03 0505 - One");
        Note("2026-12-03 0505 - Two", "Other words.");
        await p.ScanAndProcessAsync();
        Assert.Null(view.SelectedNote);
        Assert.Equal("Call the dentist.", view.TranscriptText);   // still on the page
        Assert.False(p.SaveTranscriptEdit());                    // and not written into either of the two
        Assert.Equal("Call the dentis.", Text("2026-12-03 0505 - One"));
        Assert.Equal("Other words.", Text("2026-12-03 0505 - Two"));
    });

    [Fact] public void A_transcript_that_cannot_be_saved_stays_in_the_text_and_the_user_is_told() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentis.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        var txt = Path.Combine(folder, Dentist + ".txt");
        File.Delete(txt);
        Directory.CreateDirectory(txt);   // nothing can be written there
        Assert.False(p.SaveTranscriptEdit());
        Assert.Contains(Strings.Get("TranscriptNotSaved"), view.Asked);
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.True(view.TranscriptSaveVisible);
        Directory.Delete(txt);
        Assert.True(p.SaveTranscriptEdit());
        Assert.Equal("Call the dentist.", Text(Dentist));
    });

    [Fact] public void A_saved_transcript_goes_to_Drive_right_away() => ui.Run(async () =>
    {
        WithDrive();
        Note(Dentist, "Call the dentis.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        var before = view.DriveSyncs;
        Assert.True(p.SaveTranscriptEdit());   // nothing typed: nothing to bring anywhere
        Assert.Equal(before, view.DriveSyncs);
        view.Type("Call the dentist.");
        Assert.True(p.SaveTranscriptEdit());
        Assert.Equal("Call the dentist.", Text(Dentist));
        await SyncedAfter(before);
        // Ctrl+S with only the transcript edited does the same.
        before = view.DriveSyncs;
        view.Type("Call the dentist on Monday.");
        await p.SaveEditsAsync();
        Assert.Equal("Call the dentist on Monday.", Text(Dentist));
        await SyncedAfter(before);
    });

    [Fact] public void Notes_opened_for_the_first_time_go_to_Drive_together_after_a_moment() => ui.Run(async () =>
    {
        WithDrive();
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;                           // known since the start: not new
        Note(Milk);
        const string Garden = "2026-12-04 1900 - Garden";
        Note(Garden);
        Assert.True(p.BeginManualRefresh());
        await p.RefreshNowAsync();
        Assert.True(NoteRows.IsUnread(Milk) && NoteRows.IsUnread(Garden));
        var wait = TimeSpan.FromSeconds(5);
        Assert.DoesNotContain(ui.Timers, t => t.Interval == wait);
        var before = view.DriveSyncs;

        view.SelectedNote = Milk;
        view.SelectedNote = Garden;
        Assert.False(NoteRows.IsUnread(Milk) || NoteRows.IsUnread(Garden));
        var timer = ui.Timer(wait);
        Assert.True(timer.IsEnabled);
        Assert.Equal(before, view.DriveSyncs);                 // not one sync per note
        timer.Fire();
        await SyncedAfter(before);
        Assert.Equal(before + 1, view.DriveSyncs);
        Assert.False(timer.IsEnabled);

        view.SelectedNote = Milk;                              // read already: nothing new for the other devices
        Assert.False(timer.IsEnabled);
    });

    [Fact] public void A_sync_right_away_takes_along_what_was_waiting() => ui.Run(async () =>
    {
        WithDrive();
        Note(Dentist);
        var p = await StartAsync();
        Note(Milk);
        Assert.True(p.BeginManualRefresh());
        await p.RefreshNowAsync();
        view.SelectedNote = Milk;
        var read = ui.Timer(TimeSpan.FromSeconds(5));
        Assert.True(read.IsEnabled);
        await p.ToggleStarAsync(Milk);                         // a star does not wait as long
        Assert.False(read.IsEnabled);
        var star = ui.Timer(TimeSpan.FromSeconds(2));
        Assert.True(star.IsEnabled);
        var before = view.DriveSyncs;
        view.Type("Buy oat milk.");
        Assert.True(p.SaveTranscriptEdit());
        await SyncedAfter(before);
        Assert.False(star.IsEnabled);
        Assert.Equal(before + 1, view.DriveSyncs);
    });

    [Fact] public void Ctrl_S_with_title_and_transcript_edited_brings_both_to_Drive() => ui.Run(async () =>
    {
        WithDrive();
        Note(Dentist, "Call the dentis.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        view.TitleText = "Dentist on Monday";
        var before = view.DriveSyncs;
        await p.SaveEditsAsync();
        Assert.Equal("Call the dentist.", Text("2026-12-03 0505 - Dentist on Monday"));
        Assert.False(view.TranscriptSaveVisible || view.TitleSaveVisible);
        await SyncedAfter(before);
    });

    [Fact] public void A_new_title_for_a_note_without_recording_goes_to_Drive_right_away() => ui.Run(async () =>
    {
        WithDrive();
        Note(Dentist, "Only the text is left.", audio: false);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        var before = view.DriveSyncs;
        await p.RetranscribeSelectedAsync();
        await SyncedAfter(before);
        Assert.Single(Files());
    });

    [Fact] public void Ctrl_S_saves_title_and_transcript() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentis.");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        view.TitleText = "Dentist on Monday";
        Assert.True(view.TitleSaveVisible);
        await p.SaveEditsAsync();
        const string renamed = "2026-12-03 0505 - Dentist on Monday";
        Assert.Equal([renamed + ".m4a", renamed + ".txt"], Files());
        Assert.Equal("Call the dentist.", Text(renamed));
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.False(view.TranscriptSaveVisible || view.TitleSaveVisible);
    });

    [Fact] public void Closing_deleting_and_the_settings_ask_before_unsaved_edits_are_lost() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentis."); Note(Milk);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        Assert.False(await p.ClosingAsync());   // "Keep editing"
        await p.DeleteRowAsync(Dentist);
        Assert.Empty(view.Confirmed);            // the question about deleting never came
        await p.OpenSettingsAsync(false);
        await p.RetranscribeSelectedAsync();
        Assert.Equal(4, view.DiscardAsked.Count);
        Assert.Equal(4, Files().Length);
        Assert.Equal("Call the dentist.", view.TranscriptText);
        await p.DeleteRowAsync(Milk);            // another note has no edits to lose
        Assert.Equal(4, view.DiscardAsked.Count);
        Assert.Single(view.Confirmed);
        view.Discard = true;
        Assert.True(await p.ClosingAsync());
        Assert.Equal("Call the dentis.", view.TranscriptText);
        Assert.Equal("Call the dentis.", Text(Dentist));
    });

    [Fact] public void An_edit_that_cannot_be_saved_keeps_its_note_open() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Type("Typed, then the note vanished.");
        foreach (var f in Directory.GetFiles(folder, Dentist + ".*")) File.Delete(f);   // deleted by another program
        Assert.False(p.SaveTranscript());
        Assert.True(view.TranscriptSaveVisible);   // still an open edit
        view.SelectedNote = Milk;
        await Task.Yield();
        Assert.Equal(Dentist, view.SelectedNote);
        Assert.Equal("Typed, then the note vanished.", view.TranscriptText);
        Assert.Equal(1, view.TranscriptFocused);
        Assert.False(await p.ClosingAsync());   // closing asks, "keep editing" is the answer here
        view.Discard = true;
        Assert.True(await p.ClosingAsync());
    });

    [Fact] public void A_transcript_held_by_another_program_is_shown_as_soon_as_it_can_be_read() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentist.");
        await StartAsync();
        using (new FileStream(Path.Combine(folder, Dentist + ".txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            view.SelectedNote = Dentist;   // must not end the app
            Assert.Equal(Dentist, view.SelectedNote);
            Assert.Equal("", view.TranscriptText);
            Assert.True(view.TranscriptReadOnly);   // typing would replace the text that is in the file
            Assert.Equal(Strings.Get("TranscriptReadFailed"), view.Header.Status);
        }
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();   // the next look at the folder
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.False(view.TranscriptReadOnly);
        Assert.Equal("Call the dentist.", Text(Dentist));
    });

    [Fact] public void The_search_looks_in_titles_and_transcripts() => ui.Run(async () =>
    {
        Note(Dentist, "Ask about the appointment."); Note(Milk, "And bread.");
        var p = await StartAsync();
        view.SearchText = "BREAD"; p.ApplyFilter();
        Assert.Equal([Milk], view.Notes);
        view.SearchText = "dentist appointment"; p.ApplyFilter();   // one word from the title, one from the text
        Assert.Equal([Dentist], view.Notes);
        Assert.False(view.NothingFound);
        view.SearchText = "nothing like it"; p.ApplyFilter();
        Assert.Empty(view.Notes);
        Assert.True(view.NothingFound);
        view.SearchText = ""; p.ApplyFilter();
        Assert.Equal([Milk, Dentist], view.Notes);
    });

    [Fact] public void A_note_that_arrives_later_is_unread_until_it_is_opened() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        Assert.Equal(0, view.Unread);   // what is there at the first look is not new
        Note(Milk);
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();   // the folder was quiet for a while after the change
        Assert.Equal([Milk, Dentist], view.Notes);
        Assert.Equal(1, view.Unread);
        view.UnreadOnly = true; p.ApplyFilter(keepOpen: false);
        Assert.Equal([Milk], view.Notes);
        view.SelectedNote = Milk;
        Assert.Equal(0, view.Unread);
        p.ApplyFilter();
        Assert.Equal([Milk], view.Notes);   // the open note does not vanish under the cursor
    });

    TestTimer ArrivedTimer => ui.Timer(TimeSpan.FromSeconds(1));

    [Fact] public void A_new_recording_in_the_folder_is_listed_at_once_and_processed_only_after_the_quiet_time() => ui.Run(async () =>
    {
        Note(Dentist);
        await StartAsync();
        Note("2026-12-05 0900", transcript: null);
        await TestUi.Until(() => ArrivedTimer.IsEnabled, "the new recording to be noticed");
        ArrivedTimer.Fire();
        Assert.Equal(["2026-12-05 0900", Dentist], view.Notes);
        Assert.False(ArrivedTimer.IsEnabled);
        Assert.True(ui.Timer(TimeSpan.FromSeconds(15)).IsEnabled);   // the processing still waits
        Assert.Contains("2026-12-05 0900.m4a", Files());
    });

    [Fact] public void A_new_recording_is_listed_while_a_run_transcribes_another_one() => ui.Run(async () =>
    {
        var heard = new TaskCompletionSource();
        var asked = false;
        platform.Helper = () => new HostedModelTests.FakeHost(async (_, _, _) =>
        {
            asked = true;
            await heard.Task;
            return new HostMessage { Op = "result", Text = "Call the dentist tomorrow morning.", Model = nameof(SpeechModel.Small) };
        });
        settings.AutoTranscribe = true;
        Note("2026-12-03 0505", transcript: null);
        var run = Create().LoadedAsync();
        await TestUi.Until(() => asked, "the transcription to begin");
        Note("2026-12-05 0900", transcript: null);
        await TestUi.Until(() => ArrivedTimer.IsEnabled, "the new recording to be noticed");
        // The first one may have started the timer too: until the second one was noticed, the look finds nothing of it.
        await TestUi.Until(() => { ArrivedTimer.Fire(); return view.Notes.Contains("2026-12-05 0900"); }, "the new recording in the list");
        Assert.False(run.IsCompleted);
        heard.SetResult();
        await run;
    });

    [Fact] public void A_Drive_sync_lists_what_it_brings_at_its_end() => ui.Run(async () =>
    {
        WithDrive();
        Note(Dentist);
        var p = await StartAsync();
        var gate = new TaskCompletionSource<string>();
        slowDrive = gate.Task;
        var run = p.ScanAndProcessAsync();
        await TestUi.Until(() => view.DriveBusy, "the sync to begin");
        Note(Milk);
        await TestUi.Until(() => ArrivedTimer.IsEnabled, "the new recording to be noticed");
        ArrivedTimer.Fire();
        Assert.Equal([Dentist], view.Notes);
        Assert.True(ArrivedTimer.IsEnabled);   // looks again
        gate.SetResult("token");
        await run;
        ArrivedTimer.Fire();
        Assert.Equal([Milk, Dentist], view.Notes);
        Assert.False(ArrivedTimer.IsEnabled);
    });

    [Fact] public void The_star_filter_shows_starred_notes_and_goes_with_the_other_filters() => ui.Run(async () =>
    {
        Note(Dentist, "Ask about the appointment.");
        var p = await StartAsync();
        Note(Milk, "And bread.");
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();
        view.StarredOnly = true; p.ApplyFilter(keepOpen: false);
        Assert.Empty(view.Notes);
        Assert.True(view.NothingFound);
        await p.ToggleStarAsync(Dentist);   // a star that is set while the filter is on counts at once
        Assert.Equal([Dentist], view.Notes);
        await p.ToggleStarAsync(Milk);
        Assert.Equal([Milk, Dentist], view.Notes);
        view.UnreadOnly = true; p.ApplyFilter(keepOpen: false);
        Assert.Equal([Milk], view.Notes);   // starred and unread
        view.UnreadOnly = false; view.SearchText = "appointment"; p.ApplyFilter();
        Assert.Equal([Dentist], view.Notes);
        view.SearchText = ""; p.ApplyFilter();
        view.SelectedNote = Dentist;
        await p.ToggleStarAsync(Dentist);
        Assert.Equal([Milk, Dentist], view.Notes);   // the open note does not vanish under the cursor
        await p.ToggleStarAsync(Milk);
        Assert.Equal([Dentist], view.Notes);
        view.StarredOnly = false; p.ApplyFilter(keepOpen: false);
        Assert.Equal([Milk, Dentist], view.Notes);
    });

    [Fact] public void A_long_recording_arriving_while_the_filter_is_on_is_measured_and_shown() => ui.Run(async () =>
    {
        var p = await StartAsync();
        view.LongOnly = true;
        p.ApplyFilter(keepOpen: false);
        platform.Player.Length = TimeSpan.FromMinutes(3);
        Note(Milk);
        await p.RefreshNowAsync();
        await TestUi.Until(() => view.Notes.Contains(Milk), "the long recording appears without clearing the filter");
        Assert.False(view.NothingFound);
    });

    [Fact] public void Nothing_found_waits_until_the_lengths_are_read() => ui.Run(async () =>
    {
        using var read = new ManualResetEventSlim();
        platform.Player.Reading = () => read.Wait(TimeSpan.FromSeconds(10));
        Note(Milk);
        platform.Player.Length = TimeSpan.FromSeconds(59);
        var p = await StartAsync();
        try
        {
            view.LongOnly = true; p.ApplyFilter(keepOpen: false);
            Assert.Empty(view.Notes);
            Assert.Equal((false, true), (view.NothingFound, view.ListReading));
        }
        finally { read.Set(); }
        await TestUi.Until(() => view.NothingFound, "the recording is short: nothing found");
        Assert.False(view.ListReading);
    });

    [Fact] public void The_filter_for_long_recordings_goes_with_the_others() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var p = await StartAsync();
        await TestUi.Until(() => NoteRows.Durations.ContainsKey(Milk) && NoteRows.Durations.ContainsKey(Dentist), "the lengths are read");   // or the background scan replaces the ones below
        NoteRows.Durations[Milk] = CloudUse.Long;
        NoteRows.Durations[Dentist] = CloudUse.Long - TimeSpan.FromSeconds(1);
        view.LongOnly = true; p.ApplyFilter(keepOpen: false);
        Assert.Equal([Milk], view.Notes);
        view.StarredOnly = true; p.ApplyFilter(keepOpen: false);
        Assert.Empty(view.Notes);
        Assert.True(view.NothingFound);
        view.LongOnly = view.StarredOnly = false; p.ApplyFilter(keepOpen: false);
        Assert.Equal([Milk, Dentist], view.Notes);
    });

    [Fact] public void The_button_in_the_header_leaves_a_theme_in_colors_and_comes_back() => ui.Run(async () =>
    {
        settings.Theme = "ink";
        var p = await StartAsync();
        Assert.Equal("light", p.NextTheme(systemDark: true));
        p.SwitchTheme(systemDark: true);
        Assert.Equal(("light", "light"), (view.Theme, Saved().Theme));
        Assert.Equal("ink", p.NextTheme(systemDark: true));
        p.SwitchTheme(systemDark: true);
        Assert.Equal(("ink", "ink"), (view.Theme, Saved().Theme));
        // A theme chosen in the settings: the button starts anew.
        p.SwitchTheme(systemDark: true);
        view.EditSettings = request =>
        {
            var changed = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(request.Current))!;
            (changed.Theme, changed.Colors) = ("custom", AppColors.Stored("#8FC7FF", "#FFC46B", "#F1E6CF"));
            return changed;
        };
        await p.OpenSettingsAsync(false);
        Assert.Equal(("custom", "#F1E6CF", ""), (Saved().Theme, Saved().BackgroundColor, Saved().LeftTheme));
        Assert.Equal(AppColors.Stored("#8FC7FF", "#FFC46B", "#F1E6CF"), view.Colors);
    });

    [Fact] public void The_look_Modern_is_kept_and_shows_how_the_transcripts_begin() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentist.\n\nAnd ask about Friday."); Note(Milk, transcript: null);
        var p = await StartAsync();
        Assert.Equal("", NoteRows.Opening(Dentist));   // the look "Classic" does not show it: nothing is read
        view.EditSettings = request =>
        {
            var changed = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(request.Current))!;
            changed.Look = "modern";
            return changed;
        };
        await p.OpenSettingsAsync(false);
        Assert.Equal(("dark", "modern"), (view.Theme, view.Look));
        Assert.Equal("modern", Saved().Look);
        await TestUi.Until(() => NoteRows.Opening(Dentist).Length > 0, "the transcript is read");
        Assert.Equal("Call the dentist. And ask about Friday.", NoteRows.Opening(Dentist));
        Assert.Equal("", NoteRows.Opening(Milk));
        // A correction in the open note shows in the list as well.
        view.SelectedNote = Dentist;
        view.TranscriptText = "Call the doctor."; p.TranscriptChanged();
        p.SaveTranscriptEdit();
        await TestUi.Until(() => NoteRows.Opening(Dentist) == "Call the doctor.", "the new text is read");
    });

    [Fact] public void The_beginning_of_a_transcript_is_one_line_without_marks()
    {
        Assert.Equal("", NoteRows.OpeningOf(" \n "));
        Assert.Equal(39, NoteRows.OpeningOf(string.Join("\n", Enumerable.Repeat("word", 100))).Split(' ').Length);
        var marked = UnclearMarker.Render([("Meet", 0.9f), (" Tom", 0.1f), (".", 0.9f)]);
        Assert.NotEqual("Meet Tom.", marked);
        Assert.Equal("Meet Tom.", NoteRows.OpeningOf(marked));
    }

    [Fact] public void A_star_is_kept_and_protects_from_deleting() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        await p.ToggleStarAsync(Dentist);
        Assert.True(NoteRows.IsStarred(Dentist));
        view.SelectedNote = Dentist;
        await p.DeleteRowAsync(Dentist);
        Assert.Equal([Strings.Get("StarredDelete")], view.Asked);
        Assert.Empty(view.Confirmed);
        Assert.Equal(2, Files().Length);
        await p.ToggleStarAsync(Dentist);
        await p.DeleteRowAsync(Dentist);
        UndoIsOver();
        Assert.Empty(Files());
    });

    /// <summary>The time in which a deleted note can be brought back has passed.</summary>
    void UndoIsOver() => ui.Timer(TimeSpan.FromSeconds(4)).Fire();

    [Fact] public void A_deleted_note_leaves_the_list_at_once_and_Undo_brings_it_back() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentist."); Note(Milk);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await p.DeleteSelectedAsync();
        Assert.Equal([Milk], view.Notes);
        Assert.Equal(1, view.Header.Count);
        Assert.False(view.NoteOpen);
        Assert.Equal((Strings.Get("NoteDeleted", "Dentist call"), true), (view.Bar, view.BarUndo));
        Assert.Equal(4, Files().Length);          // nothing happened to the files yet
        await p.ScanAndProcessAsync();            // a look at the folder does not bring it back
        Assert.Equal([Milk], view.Notes);
        p.UndoDelete();
        Assert.Null(view.Bar);
        Assert.Equal([Milk, Dentist], view.Notes);
        Assert.Equal((Dentist, "Call the dentist."), (view.SelectedNote, view.TranscriptText));
        Assert.Equal(0, view.Unread);             // it was read before
        UndoIsOver();
        Assert.Equal(4, Files().Length);

        // Another note is open by now: that one stays.
        await p.DeleteSelectedAsync();
        view.SelectedNote = Milk;
        p.UndoDelete();
        Assert.Equal(Milk, view.SelectedNote);
        Assert.Equal([Milk, Dentist], view.Notes);
    });

    [Fact] public void What_was_measured_goes_with_a_deleted_recording_but_not_with_a_renamed_one() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var store = platform.Lab.Store;
        string StampOf(string name) => AnalysisStore.Identify(new FileInfo(Path.Combine(folder, name + ".m4a")))!;
        File.SetLastWriteTimeUtc(Path.Combine(folder, Milk + ".m4a"), new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc));
        string dentist = StampOf(Dentist), milk = StampOf(Milk);
        var p = await StartAsync();
        foreach (var stamp in new[] { dentist, milk }) store.Write(stamp, "400t", new([0.5f], 1, 1, null, 0));

        view.SelectedNote = Milk;
        view.TitleText = "Oat milk";
        await p.CommitRenameAsync();
        view.SelectedNote = Dentist;
        await p.DeleteSelectedAsync();
        UndoIsOver();
        Assert.Single(Directory.GetFiles(folder, "*.m4a"));
        Assert.NotNull(store.Read(dentist, "400t"));   // in a moment, not with every change
        ui.Timer(TimeSpan.FromSeconds(30)).Fire();
        await TestUi.Until(() => store.Read(dentist, "400t") == null, "the entry of the deleted recording is gone");
        Assert.NotNull(store.Read(milk, "400t"));
    });

    [Fact] public void Only_the_last_deleted_note_can_be_brought_back() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var p = await StartAsync();
        await p.DeleteRowAsync(Dentist);
        await p.DeleteRowAsync(Milk);
        Assert.Equal([Milk + ".m4a", Milk + ".txt"], Files());
        Assert.True(view.BarUndo);
        p.UndoDelete();
        Assert.Equal([Milk], view.Notes);
        Assert.Equal(2, Files().Length);
    });

    [Fact] public void A_note_that_waits_to_be_deleted_goes_when_the_window_closes_or_hides() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        settings.CloseAction = "tray";
        var p = await StartAsync();
        await p.DeleteRowAsync(Dentist);
        Assert.False(await p.ClosingAsync());   // into the tray
        Assert.Equal([Milk + ".m4a", Milk + ".txt"], Files());
        await p.DeleteRowAsync(Milk);
        p.Closed();
        Assert.Empty(Files());
    });

    [Fact] public void A_note_that_waits_to_be_deleted_is_followed_when_it_gets_its_title() => ui.Run(async () =>
    {
        const string raw = "2026-12-05 0700", titled = raw + " - Bread";
        Note(raw, transcript: null);
        var p = await StartAsync();
        await p.DeleteRowAsync(raw);
        File.Move(Path.Combine(folder, raw + ".m4a"), Path.Combine(folder, titled + ".m4a"));   // a run finished it
        File.WriteAllText(Path.Combine(folder, titled + ".txt"), "Buy bread.");
        await p.ScanAndProcessAsync();
        Assert.Empty(view.Notes);
        UndoIsOver();
        Assert.Empty(Files());
    });

    [Fact] public void A_note_that_cannot_be_deleted_is_back_in_the_list() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        await p.DeleteRowAsync(Dentist);
        await p.ToggleStarAsync(Dentist);   // starred meanwhile, for example on the phone
        UndoIsOver();
        Assert.Equal([Dentist], view.Notes);
        Assert.Equal(2, Files().Length);
        Assert.Single(view.Asked);
    });

    // ---- Adding audio files ----

    string Outside(string name, string content, DateTime? written = null)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "elsewhere")).FullName, name);
        File.WriteAllText(path, content);
        if (written is { } t) File.SetLastWriteTime(path, t);
        return path;
    }

    [Fact] public void An_added_file_keeps_its_name_as_title_and_is_opened() => ui.Run(async () =>
    {
        Note(Milk);
        var p = await StartAsync();
        var file = Outside("Interview: part 1.mp3".Replace(":", ""), "an interview", new DateTime(2026, 12, 6, 14, 5, 0));
        view.PickedAudio = [file];
        await p.AddAudioAsync();
        const string name = "2026-12-06 1405 - Interview part 1";
        Assert.Equal(name, view.SelectedNote);
        Assert.Equal([name, Milk], view.Notes);
        Assert.True(File.Exists(file));                    // a copy: the original stays where it is
        Assert.Equal(Strings.Get("AudioAddedOne"), view.Bar);
        Assert.False(view.BarUndo);
        // The same file again: no second copy, its note is opened.
        view.SelectedNote = Milk;
        await p.AddAudioAsync([file]);
        Assert.Equal(name, view.SelectedNote);
        Assert.Equal(3, Files().Length);
    });

    [Fact] public void A_note_deleted_while_files_are_added_can_be_brought_back_or_goes_in_the_end() => ui.Run(async () =>
    {
        Note(Milk); Note(Dentist);
        var p = await StartAsync();
        var when = new DateTime(2026, 12, 6, 14, 5, 0);
        async Task DeleteWhileAdding(string file)
        {
            using var deleted = new ManualResetEventSlim();
            var add = p.AddAudioAsync(new HeldFiles([file], deleted));   // else the adding may be over before the note is deleted
            Assert.Equal(Strings.Get("AddingAudio"), view.Bar);
            await p.DeleteRowAsync(Milk);
            deleted.Set();
            await add;
            Assert.DoesNotContain(Milk, view.Notes);
            Assert.Equal((Strings.Get("NoteDeleted", NoteNaming.TitleOf(Milk)), true), (view.Bar, view.BarUndo));
        }
        await DeleteWhileAdding(Outside("One.m4a", "1", when));
        p.UndoDelete();
        Assert.Contains(Milk, view.Notes);
        await DeleteWhileAdding(Outside("Notes.docx", "nothing that can be added"));
        UndoIsOver();
        Assert.Null(view.Bar);
        Assert.Empty(Files().Where(f => f.Contains(Milk)));
    });

    /// <summary>Files that can only be gone through once <paramref name="go"/> is set.</summary>
    sealed class HeldFiles(string[] files, ManualResetEventSlim go) : IReadOnlyList<string>
    {
        public int Count => files.Length;
        public string this[int index] => files[index];
        public IEnumerator<string> GetEnumerator()
        {
            Assert.True(go.Wait(TimeSpan.FromSeconds(10)), "The files were not released.");
            foreach (var f in files) yield return f;
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact] public void Several_files_are_added_together_and_what_is_no_audio_is_named() => ui.Run(async () =>
    {
        var p = await StartAsync();
        var when = new DateTime(2026, 12, 6, 14, 5, 0);
        await p.AddAudioAsync([Outside("One.m4a", "1", when), Outside("Two.m4a", "2", when), Outside("Notes.docx", "3"), Outside("Empty.mp3", "")]);
        Assert.Equal(["2026-12-06 1405 (2) - Two", "2026-12-06 1405 - One"], view.Notes.Order(StringComparer.Ordinal));
        Assert.Null(view.SelectedNote);
        Assert.Equal(Strings.Get("AudioAdded", 2), view.Bar);
        Assert.Contains(Strings.Get("AddUnsupported", "Notes.docx"), view.Asked.Single());
        Assert.Contains("Empty.mp3", view.Asked.Single());
    });

    [Fact] public void An_added_file_is_transcribed_but_keeps_its_name() => ui.Run(async () =>
    {
        settings.AutoTranscribe = true;
        platform.Helper = () => Hears("Call the dentist tomorrow morning.");
        var p = await StartAsync();
        await p.AddAudioAsync([Outside(Dentist + ".m4a", "from an old folder")]);   // once came from Jotter: time and title stay
        await TestUi.Until(() => File.Exists(Path.Combine(folder, Dentist + ".txt")), "the file is transcribed");
        Assert.Equal([Dentist], view.Notes);
    });

    // ---- The first start ----

    [Fact] public void The_first_start_offers_a_folder_and_asks_how_to_transcribe() => ui.Run(async () =>
    {
        (settings.Folder, settings.AlphaNoticeShown) = ("", false);
        var offered = "";
        view.Welcome = f => { offered = f; Assert.False(Directory.Exists(f)); return new(TranscribeWay.OnThisPc, f); };
        await StartAsync();
        Assert.True(Directory.Exists(offered));
        Assert.Equal((offered, true, true), (Saved().Folder, Saved().AlphaNoticeShown, Saved().AutoTranscribe));
        Assert.True(view.AutoTranscribe);
        Assert.Equal(offered, view.Header.Folder);
        Assert.Empty(view.Asked);   // the notice about the alpha version is on the page
    });

    [Fact] public void Closing_the_page_of_the_first_start_changes_nothing() => ui.Run(async () =>
    {
        (settings.Folder, settings.AlphaNoticeShown) = ("", false);
        await StartAsync();
        Assert.Equal(1, view.Welcomed);
        Assert.Equal(("", false), (settings.Folder, settings.AlphaNoticeShown));   // it comes again at the next start
        Assert.Equal(Strings.Get("FolderNotSet"), view.Header.Status);
        Assert.False(Directory.Exists(Path.Combine(data, "Jotter")));
    });

    [Theory, InlineData(true), InlineData(false)]
    public void The_cloud_service_opens_its_settings_and_only_a_service_switches_transcribing_on(bool set) => ui.Run(async () =>
    {
        (settings.Folder, settings.AlphaNoticeShown) = ("", false);
        view.Welcome = f => new(TranscribeWay.Cloud, f);
        var online = false;
        view.EditSettings = r =>
        {
            online = r.OpenOnline;
            if (!set) return null;
            var changed = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(r.Current))!;
            changed.Api.TranscribeEnabled = true;
            return changed;
        };
        await StartAsync();
        Assert.True(online);
        Assert.Equal(set, settings.AutoTranscribe);
    });

    [Fact] public void An_installation_with_a_folder_is_not_asked() => ui.Run(async () =>
    {
        settings.AlphaNoticeShown = false;
        await StartAsync();
        Assert.Equal(0, view.Welcomed);
        Assert.Equal([Strings.Get("AlphaNotice")], view.Asked);
        Assert.Equal(folder, settings.Folder);
    });

    // ---- The list, again ----

    [Fact] public void The_bin_of_a_list_entry_deletes_that_note_not_the_open_one() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await p.DeleteRowAsync(Milk);
        Assert.Single(view.Confirmed);   // the usual question
        UndoIsOver();
        Assert.Equal([Dentist + ".m4a", Dentist + ".txt"], Files());
        Assert.Equal([Dentist], view.Notes);
        Assert.Equal(Dentist, view.SelectedNote);
        Assert.True(view.NoteOpen);
    });

    [Fact] public void The_bin_of_a_list_entry_respects_the_star_and_a_No() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var p = await StartAsync();
        await p.ToggleStarAsync(Milk);
        await p.DeleteRowAsync(Milk);
        Assert.Equal([Strings.Get("StarredDelete")], view.Asked);
        Assert.Empty(view.Confirmed);
        view.Confirm = (false, false);
        await p.DeleteRowAsync(Dentist);
        Assert.Single(view.Confirmed);
        Assert.Equal(4, Files().Length);
    });

    [Fact] public void Deleting_asks_first_and_No_keeps_the_note() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Confirm = (false, true);   // "Cancel" with "Don't ask again" ticked: neither deleted nor remembered
        await p.DeleteRowAsync(Dentist);
        Assert.Single(view.Confirmed);
        Assert.Equal(2, Files().Length);
        Assert.True(settings.ConfirmDelete);
    });

    [Fact] public void Deleting_with_Dont_ask_again_removes_the_note_and_remembers_the_answer() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.Confirm = (true, true);
        await p.DeleteRowAsync(Dentist);
        UndoIsOver();
        Assert.Equal([Milk + ".m4a", Milk + ".txt"], Files());
        Assert.Equal([Milk], view.Notes);
        Assert.Null(view.SelectedNote);
        Assert.False(view.NoteOpen);
        Assert.False(Saved().ConfirmDelete);
        view.SelectedNote = Milk;
        await p.DeleteRowAsync(Milk);
        Assert.Single(view.Confirmed);   // not asked a second time
        UndoIsOver();
        Assert.Empty(Files());
    });

    [Theory, InlineData(false), InlineData(true)]
    public void Deleting_another_note_leaves_the_open_one_as_it_is(bool rebuilds) => ui.Run(async () =>
    {
        const string bread = "2026-12-05 0700 - Bread";
        Note(Dentist, "Call the dentist."); Note(Milk); Note(bread);
        view.RebuildsList = rebuilds;   // the window may clear the selection when its list changes, or keep it
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.WavePeaks != null, "the waveform is shown");
        var drawn = view.RowsRedrawn;
        File.WriteAllText(Path.Combine(folder, Dentist + ".txt"), "Call the dentist on Monday.");   // written meanwhile
        await p.DeleteRowAsync(bread);
        UndoIsOver();
        Assert.Equal([Milk, Dentist], view.Notes);
        Assert.Equal(Dentist, view.SelectedNote);
        Assert.True(view.NoteOpen && view.CanDelete && view.CanPlay);
        Assert.Equal("Dentist call", view.TitleText);
        Assert.Equal("Call the dentist on Monday.", view.TranscriptText);
        await TestUi.Until(() => view.WavePeaks != null, "the waveform is shown");
        Assert.Equal(drawn, view.RowsRedrawn);   // no mark of the other entries changed

        // The recording of the open note goes away together with another note: its page is one without a player now.
        File.Delete(Path.Combine(folder, Dentist + ".m4a"));
        await p.DeleteRowAsync(Milk);
        Assert.Equal(Dentist, view.SelectedNote);
        Assert.False(view.CanPlay);
        Assert.Null(view.WavePeaks);
    });

    [Fact] public void Renaming_changes_only_the_title_and_takes_star_and_edits_along() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentis.");
        var p = await StartAsync();
        await p.ToggleStarAsync(Dentist);
        view.SelectedNote = Dentist;
        view.Type("Call the dentist.");
        view.TitleText = "  Dentist on Monday ";
        Assert.True(view.TitleSaveVisible);
        await p.CommitRenameAsync();
        const string renamed = "2026-12-03 0505 - Dentist on Monday";
        Assert.Equal([renamed + ".m4a", renamed + ".txt"], Files());
        Assert.Equal([renamed], view.Notes);
        Assert.Equal(renamed, view.SelectedNote);
        Assert.Equal("Dentist on Monday", view.TitleText);
        Assert.False(view.TitleSaveVisible);
        Assert.True(NoteRows.IsStarred(renamed));
        // The transcript edit is still open in its box and is saved under the new name.
        Assert.Equal("Call the dentis.", Text(renamed));
        Assert.Equal("Call the dentist.", view.TranscriptText);
        Assert.True(view.TranscriptSaveVisible);
        Assert.True(p.SaveTranscript());
        Assert.Equal("Call the dentist.", Text(renamed));
        Assert.Equal([renamed + ".m4a", renamed + ".txt"], Files());
    });

    [Fact] public void Leaving_the_title_box_saves_nothing_and_an_emptied_title_gets_its_text_back() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.TitleText = "Dentist on Monday";
        p.TitleLostFocus();
        Assert.Equal("Dentist on Monday", view.TitleText);
        Assert.True(view.TitleSaveVisible);
        Assert.Equal([Dentist + ".m4a", Dentist + ".txt"], Files());
        view.TitleText = "  ";
        Assert.False(view.TitleSaveVisible);   // a note cannot lose its title: nothing to save
        p.TitleLostFocus();
        Assert.Equal("Dentist call", view.TitleText);
    });

    [Fact] public void An_emptied_title_or_Esc_keeps_the_name() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.TitleText = "   ";
        await p.CommitRenameAsync();
        Assert.Equal("Dentist call", view.TitleText);
        view.TitleText = "Half typed";
        p.ResetTitle();
        Assert.Equal("Dentist call", view.TitleText);
        Assert.Equal([Dentist + ".m4a", Dentist + ".txt"], Files());
    });

    [Fact] public void The_info_window_gets_the_rows_of_the_open_note() => ui.Run(async () =>
    {
        Note(Dentist);
        platform.Player.Length = TimeSpan.FromSeconds(75);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await p.ShowInfoAsync();
        var rows = view.Info!.ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal(Dentist + ".m4a", rows[Strings.Get("InfoFileName")]);
        Assert.Equal("1:15", rows[Strings.Get("InfoDuration")]);
        Assert.Equal("2026-12-03 05:05", rows[Strings.Get("InfoRecorded")]);
        Assert.True(view.CanInfo);
    });

    // ---- Playback ----

    [Fact] public void Pause_keeps_the_place_and_the_end_goes_back_to_the_start() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        p.PlayPause();
        var first = platform.Player.Opened.Single();
        Assert.True(first.Playing && view.Playing);
        first.Position = TimeSpan.FromSeconds(20);
        p.PlayPause();
        Assert.True(first.Disposed);
        Assert.False(view.Playing);
        Assert.Equal(TimeSpan.FromSeconds(20), view.Position);
        p.PlayPause();
        var second = platform.Player.Opened[1];
        Assert.Equal(TimeSpan.FromSeconds(20), second.Position);
        second.Finish();
        Assert.False(view.Playing);
        Assert.Equal(TimeSpan.Zero, view.Position);
        Assert.Null(p.PlayingFraction);
    });

    [Fact] public void Another_speed_continues_at_the_same_place() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        p.PlayPause();
        platform.Player.Opened[0].Position = TimeSpan.FromSeconds(30);
        p.NextSpeed();
        Assert.Equal(1.25, view.Speed);
        var faster = platform.Player.Opened[1];
        Assert.Equal(1.25, faster.Speed);
        Assert.Equal(TimeSpan.FromSeconds(30), faster.Position);
        Assert.True(faster.Playing && view.Playing);
        Assert.Equal(0.5, p.PlayingFraction);
    });

    [Fact] public void Skipping_stays_inside_the_recording_and_works_while_stopped() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        p.Skip(-5);
        Assert.Equal(TimeSpan.Zero, view.Position);
        p.Skip(5); p.Skip(5);
        Assert.Equal(TimeSpan.FromSeconds(10), view.Position);
        p.Skip(500);
        Assert.Equal(TimeSpan.FromSeconds(59.7), view.Position);
        p.SeekDrag(TimeSpan.FromSeconds(12));   // held: only a preview
        Assert.True(p.Dragging);
        p.SeekDrop(TimeSpan.FromSeconds(15));
        p.PlayPause();
        Assert.Equal(TimeSpan.FromSeconds(15), platform.Player.Opened.Single().Position);
    });

    /// <summary>The long silence of the fake recording goes from 15.35 to 29.75 seconds.</summary>
    static readonly IReadOnlyList<Pause> Silence = [new(15_350, 29_750)];

    [Fact] public void Silence_is_skipped_only_with_the_setting() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.WavePeaks != null, "the recording is measured");
        p.PlayPause();
        Assert.Empty(platform.Player.Opened[0].Skips);
        view.EditSettings = r => { var s = new SettingsForm(r.Current).Result; s.SkipSilence = true; return s; };
        await p.OpenSettingsAsync(false);
        Assert.True(Saved().SkipSilence);
        p.PlayPause();
        Assert.Equal(Silence, platform.Player.Opened[1].Skips);
    });

    [Fact] public void A_recording_that_is_measured_while_it_plays_skips_its_silence_from_then_on() => ui.Run(async () =>
    {
        settings.SkipSilence = true;
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        p.PlayPause();   // at once: the window had no time to show the waveform
        var playing = platform.Player.Opened.Single();
        Assert.Empty(playing.Skips);
        await TestUi.Until(() => view.WavePeaks != null, "the recording is measured");
        Assert.Equal(Silence, playing.Skips);
    });

    [Fact] public void Skipped_silence_counts_for_no_button_and_no_click() => ui.Run(async () =>
    {
        settings.SkipSilence = true;
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.WavePeaks != null, "the recording is measured");
        p.PlayPause();
        var playing = platform.Player.Opened.Single();
        playing.Position = TimeSpan.FromSeconds(31.75);
        p.Skip(-5);   // two seconds after the silence and three before it
        Assert.Equal(12.35, view.Position.TotalSeconds, 6);
        p.Skip(5);
        Assert.Equal(31.75, view.Position.TotalSeconds, 6);
        p.SeekDrop(TimeSpan.FromSeconds(20));   // clicked into the silence: on behind it
        Assert.Equal(29.75, playing.Position.TotalSeconds, 6);
        Assert.Equal(29.75, view.Position.TotalSeconds, 6);
        p.PlayPause();
        p.SeekDrop(TimeSpan.FromSeconds(20));   // stopped: the place stays where it was clicked
        Assert.Equal(20, view.Position.TotalSeconds, 6);
        p.PlayPause();
        Assert.Equal(29.75, platform.Player.Opened[1].Position.TotalSeconds, 6);
        Assert.Equal(Silence, platform.Player.Opened[1].Skips);
    });

    [Fact] public void Silence_of_another_version_of_the_audio_is_not_skipped() => ui.Run(async () =>
    {
        settings.SkipSilence = true;
        Note(Dentist);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.WavePeaks != null, "the recording is measured");
        // Trimmed by another program: the old places lie in the speech now.
        File.WriteAllText(Path.Combine(folder, Dentist + ".m4a"), "shorter");
        p.PlayPause();
        Assert.Empty(platform.Player.Opened.Single().Skips);
    });

    [Fact] public void Choosing_another_note_stops_playback() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        p.PlayPause();
        view.SelectedNote = Milk;
        Assert.True(platform.Player.Opened.Single().Disposed);
        Assert.False(view.Playing);
        Assert.Equal(TimeSpan.Zero, view.Position);
    });

    [Fact] public void The_passage_that_is_heard_is_marked_while_playing_and_where_it_was_paused() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentist. Ask for Monday. Bring the papers."); Note(Milk);
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        Assert.Null(view.Heard);
        p.PlayPause();
        Assert.Equal("Call the dentist.", view.Heard);
        var playing = platform.Player.Opened.Single();
        playing.Position = TimeSpan.FromSeconds(30);   // the middle of the 60 seconds
        ui.Timers.First(t => t.Interval == TimeSpan.FromMilliseconds(100)).Fire();
        Assert.Equal("Ask for Monday.", view.Heard);
        p.PlayPause();
        Assert.Equal("Ask for Monday.", view.Heard);
        p.SeekDrag(TimeSpan.FromSeconds(50));
        Assert.Equal("Bring the papers.", view.Heard);
        p.SeekDrop(TimeSpan.FromSeconds(50));
        // Typed text moves the passages; what is marked always lies in the text of the box.
        view.Type("Bring the papers.");
        Assert.Equal("Bring the papers.", view.Heard);
        p.PlayPause();
        platform.Player.Opened[1].Finish();
        Assert.Null(view.Heard);
        p.SeekDrop(TimeSpan.FromSeconds(50));
        view.Discard = true;
        view.SelectedNote = Milk;
        await TestUi.Until(() => view.SelectedNote == Milk, "the other note is open");
        Assert.Null(view.Heard);
    });

    [Fact] public void Words_of_the_local_model_mark_the_exact_passage_also_after_a_correction() => ui.Run(async () =>
    {
        settings.AutoTranscribe = true;
        platform.Sound = LongAudioTests.Wav(60, (5, 40));
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        platform.Helper = () => Hears("Call the dentist. Ask for Monday.", (0, "Call"), (500, "the"), (1000, "dentist."), (40_000, "Ask"), (41_000, "for"), (42_000, "Monday."));
        var p = await StartAsync();
        var name = Assert.Single(view.Notes);
        Assert.Equal("Call the dentist.\n\nAsk for Monday.", Text(name));   // a paragraph after the pause
        view.SelectedNote = name;
        p.SeekDrop(TimeSpan.FromSeconds(35));   // by its place in the text it would be the second sentence
        Assert.Equal("Call the dentist.", view.Heard);
        view.Type("Call the dentist today.\n\nAsk for Tuesday.");
        Assert.Equal("Call the dentist today.", view.Heard);
        p.SaveTranscriptEdit();
        view.SelectedNote = null;
        view.SelectedNote = name;
        p.SeekDrop(TimeSpan.FromSeconds(39));
        Assert.Equal("Call the dentist today.", view.Heard);
        p.SeekDrop(TimeSpan.FromSeconds(41));
        Assert.Equal("Ask for Tuesday.", view.Heard);
    });

    [Fact] public void Pauses_are_shown_in_the_waveform_and_go_with_it() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk, audio: false);
        await StartAsync();
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.WavePeaks != null, "the waveform is shown");
        Assert.Equal([(0.25, 0.5)], view.WavePauses);
        view.SelectedNote = Milk;
        Assert.Null(view.WavePeaks);
        Assert.Empty(view.WavePauses);
    });

    [Fact] public void A_recording_measured_before_has_its_audio_line_at_once() => ui.Run(async () =>
    {
        Note(Dentist); Note(Milk);
        platform.Lab.Before[Dentist] = new([0.2f], 2, null);
        platform.Lab.History.Mark(Path.Combine(folder, Dentist + ".m4a"), declicked: true);
        await StartAsync();
        view.SelectedNote = Dentist;
        // No waiting here: this is what the first picture shows.
        Assert.Equal(["De-clicked", "Remove noise", "Normalize volume"], view.AudioActions!.Select(a => a.Text));
        Assert.NotNull(view.WavePeaks);
        Assert.False(view.AudioExpected);
        // Not measured yet: only the room for the line, until it is.
        view.SelectedNote = Milk;
        Assert.True(view.AudioExpected);
        Assert.Null(view.AudioActions);
        await TestUi.Until(() => view.AudioActions != null, "the recording is measured");
        Assert.False(view.AudioExpected);
    });

    [Fact] public void Removing_noise_is_offered_and_done_once() => ui.Run(async () =>
    {
        Note(Dentist);
        settings.BackupOriginals = true;
        await StartAsync();
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.AudioActions != null, "the recording is measured");
        view.AudioActions!.Single(a => a.Text == Strings.Get("DenoiseNow")).Click!();
        await TestUi.Until(() => view.AudioActions!.Any(a => a.Text == Strings.Get("Denoised")), "the noise is removed");
        Assert.Equal((false, true), platform.ToolsAsked[^1]);
        Assert.Null(view.AudioActions!.Single(a => a.Text == Strings.Get("Denoised")).Click);
        Assert.True(platform.Lab.History.Read(Path.Combine(folder, Dentist + ".m4a")) is { Denoised: true, Declicked: false });
    });

    [Fact] public void New_recordings_lose_their_noise_when_the_switch_is_on() => ui.Run(async () =>
    {
        settings.AutoTranscribe = settings.DenoiseAudio = true;
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        platform.Helper = () => Hears("Call the dentist tomorrow morning.");
        await StartAsync();
        await TestUi.Until(() => Files().Any(f => f.EndsWith(".txt")), "the recording is transcribed");
        Assert.Contains((false, true), platform.ToolsAsked);
    });

    // ---- Runs ----

    [Fact] public void With_Auto_transcribe_off_a_new_recording_is_listed_but_not_touched() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        await StartAsync();
        Assert.False(view.AutoTranscribe);
        Assert.Equal(["Recording 7"], view.Notes);
        Assert.Equal(["Recording 7.m4a"], Files());
        Assert.Equal(0, platform.HelperStarts);
        Assert.Empty(view.Strip);
        Assert.EndsWith(Strings.Get("ProcessingOff"), view.Header.Status);
    });

    [Fact] public void A_new_recording_is_transcribed_named_and_shown() => ui.Run(async () =>
    {
        var recording = Path.Combine(folder, "Recording 7.m4a");
        File.WriteAllText(recording, "audio");
        File.SetLastWriteTime(recording, new DateTime(2026, 12, 3, 5, 5, 0));
        settings.AutoTranscribe = true;
        platform.Helper = () => Hears("Call the dentist tomorrow morning.");
        await StartAsync();
        var name = Assert.Single(view.Notes);
        Assert.Matches(new Regex(@"^\d{4}-\d\d-\d\d \d{4} - Call the dentist"), name);
        Assert.Equal([name + ".m4a", name + ".txt"], Files());
        Assert.Equal("Call the dentist tomorrow morning.", Text(name));
        Assert.Equal(1, platform.HelperStarts);
        Assert.Equal("open", view.Strip[0]);
        Assert.Equal("done", view.Strip[^1]);
        Assert.EndsWith(Strings.Get("Ready"), view.Header.Status);
        // What made the transcript is in the info window.
        view.SelectedNote = name;
        await started!.ShowInfoAsync();
        Assert.Contains(view.Info!, r => r.Label == Strings.Get("InfoTranscription") && r.Value.StartsWith(Strings.Get("InfoLocal")));
    });

    async Task<string?> TitleRowAsync(MainPresenter p, string name)
    {
        view.SelectedNote = name;
        await p.ShowInfoAsync();
        return view.Info!.FirstOrDefault(r => r.Label == Strings.Get("InfoTitle")).Value;
    }

    /// <summary>The speech model hears a sentence; the AI model answers with <paramref name="title"/> (null: it fails).</summary>
    static IHostLink HearsAndTitles(string? title) => new HostedModelTests.FakeHost((r, _, _) => Task.FromResult(r.Op == "ask"
        ? new HostMessage { Op = "result", Text = title, UsingGpu = true }
        : new HostMessage { Op = "result", Text = "Call the dentist tomorrow morning.", Model = nameof(SpeechModel.Small) }));

    [Fact] public void The_info_window_names_the_model_of_the_title_until_the_user_gives_another_one() => ui.Run(async () =>
    {
        settings.AutoTranscribe = settings.UseLlm = true;
        Note("2026-12-03 0505", transcript: null);
        platform.Helper = () => HearsAndTitles("Dentist appointment");
        var p = await StartAsync();
        const string named = "2026-12-03 0505 - Dentist appointment";
        await TestUi.Until(() => Files().Contains(named + ".txt"), "the recording gets its title");
        Assert.Equal($"{Strings.Get("InfoLocal")} · Qwen2.5 3B · GPU", await TitleRowAsync(p, named));
        var labels = view.Info!.Select(r => r.Label).ToList();
        Assert.Equal(labels.IndexOf(Strings.Get("InfoTranscription")) + 1, labels.IndexOf(Strings.Get("InfoTitle")));

        view.TitleText = "My own title";
        await p.CommitRenameAsync();
        Assert.Null(await TitleRowAsync(p, "2026-12-03 0505 - My own title"));
    });

    [Fact] public void A_plain_title_is_not_said_to_come_from_a_model() => ui.Run(async () =>
    {
        settings.AutoTranscribe = settings.UseLlm = true;
        Note("2026-12-03 0505", transcript: null);
        platform.Helper = () => HearsAndTitles(null);
        var p = await StartAsync();
        await TestUi.Until(() => Files().Any(f => f.EndsWith(".txt")), "the recording is transcribed");
        Assert.Null(await TitleRowAsync(p, Assert.Single(view.Notes)));
        Assert.Contains(view.Info!, r => r.Label == Strings.Get("InfoTranscription"));
    });

    /// <summary>A Google whose billing account is empty: every request is answered with status 402.</summary>
    static async Task RefuseForCreditAsync(System.Net.Sockets.TcpListener google)
    {
        const string body = """{"error":{"code":402,"message":"Your prepayment credits are depleted.","status":"RESOURCE_EXHAUSTED"}}""";
        try
        {
            while (true)
            {
                using var client = await google.AcceptTcpClientAsync();
                using var reader = new StreamReader(client.GetStream());
                var length = 0;
                while (await reader.ReadLineAsync() is { Length: > 0 } line)
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line[15..]);
                var rest = new char[length];
                await reader.ReadBlockAsync(rest);   // all ASCII, so characters are bytes
                await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 402 Payment Required\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
            }
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ObjectDisposedException) { /* the test is over */ }
    }

    [Theory]
    [InlineData("ask", true, true)]
    [InlineData("ask", false, false)]
    [InlineData("always", false, true)]
    [InlineData("never", false, false)]
    public void Missing_Gemini_credit_is_explained_and_the_local_model_stands_in_only_if_wanted(string mode, bool yes, bool transcribed) => ui.Run(async () =>
    {
        var google = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        google.Start();
        var answering = RefuseForCreditAsync(google);
        try
        {
            settings.Api.TranscribeEnabled = true;
            settings.Api.TranscribeProvider = "gemini";
            settings.Api.For("gemini").Endpoint = $"http://localhost:{((System.Net.IPEndPoint)google.LocalEndpoint).Port}";
            settings.FallbackMode = mode;
            settings.AutoTranscribe = true;
            view.CreditAnswer = yes;
            platform.Helper = () => Hears("Call the dentist tomorrow morning.");
            Note("2026-12-03 0505", transcript: null);
            Note("2026-12-04 0505", transcript: null);
            await StartAsync();
            await TestUi.Until(() => view.CreditShown.Count > 0, "the explanation");
            // Once for the whole run, and with a question only when the settings leave it open.
            var question = mode == "ask" ? Strings.Get("GeminiCreditAsk", Strings.Get("FallbackTaskTranscription")) : null;
            Assert.Equal([question], view.CreditShown);
            Assert.Empty(view.Asked);
            Assert.Equal(transcribed ? 2 : 0, Files().Count(f => f.EndsWith(".txt")));
            Assert.Contains(Strings.Get("GeminiCreditTitle"), view.Strip[^1]);
            Assert.DoesNotContain("402", view.Strip[^1]);
        }
        finally { google.Stop(); await answering; }
    });

    [Fact] public void A_failed_run_stays_visible_and_Retry_runs_it_again() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        settings.AutoTranscribe = true;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, die) => { die(); return new TaskCompletionSource<HostMessage>().Task; });
        var p = await StartAsync();
        Assert.StartsWith("problem: ", view.Strip[^1]);
        Assert.True(view.StripRetry);
        Assert.True(view.Lights.Cpu.Failed);
        Assert.Equal(["Recording 7.m4a"], Files());   // kept as it was

        platform.Helper = () => Hears("Now it works fine.");
        p.Retry();
        await TestUi.Until(() => Files().Length == 2 && view.Strip[^1] == "done", "the retried run finishes");
        Assert.False(view.StripRetry);
        Assert.False(view.Lights.Cpu.Failed);
    });

    [Fact] public void Cancel_stops_the_run_and_the_recording_waits_for_a_fresh_start() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        settings.AutoTranscribe = true;
        // The helper stays after a cancelled request: the first one never ends, later ones answer.
        var requests = 0;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => Interlocked.Increment(ref requests) == 1
            ? new TaskCompletionSource<HostMessage>().Task
            : Task.FromResult(new HostMessage { Op = "result", Text = "Taken up again.", Model = nameof(SpeechModel.Small) }));
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress") && view.StripCancellable, "the run transcribes and can be cancelled");
        p.Cancel();
        Assert.Equal("cancelling", view.Strip[^1]);
        Assert.Equal(Strings.Get("Cancelling"), view.StripText);
        await run;
        Assert.Equal("close", view.Strip[^1]);
        Assert.Equal(["Recording 7.m4a"], Files());

        // Not started again by itself (folder change, the 2-minute look) ...
        await p.ScanAndProcessAsync();
        Assert.Equal(1, requests);
        // ... but by the Auto-transcribe switch.
        p.TogglePause();
        p.TogglePause();
        await TestUi.Until(() => Files().Length == 2, "the recording is processed after the switch");
        Assert.Equal(2, requests);
    });

    /// <summary>What a click on the refresh button does in the window. False when the click was not taken.</summary>
    static async Task<bool> Refresh(MainPresenter p)
    {
        if (!p.BeginManualRefresh()) return false;
        await p.RefreshNowAsync();
        return true;
    }

    [Fact] public void The_refresh_button_takes_up_cancelled_recordings_but_never_starts_a_second_run() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        settings.AutoTranscribe = true;
        var requests = 0;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => Interlocked.Increment(ref requests) == 1
            ? new TaskCompletionSource<HostMessage>().Task
            : Task.FromResult(new HostMessage { Op = "result", Text = "Taken up again.", Model = nameof(SpeechModel.Small) }));
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress") && view.StripCancellable, "the run transcribes and can be cancelled");
        Assert.False(await Refresh(p));   // the run is on it already
        p.Cancel();
        await run;
        await p.ScanAndProcessAsync();   // not by itself
        Assert.Equal(1, requests);

        Assert.True(await Refresh(p));
        Assert.Equal(2, requests);
        Assert.Equal(2, Files().Length);
        await Refresh(p);   // nothing left to do
        Assert.Equal(2, requests);
    });

    [Fact] public void The_refresh_button_transcribes_nothing_while_Auto_transcribe_is_off() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        platform.Helper = () => Hears("Not wanted.");
        var p = await StartAsync();
        File.WriteAllText(Path.Combine(folder, "Recording 8.m4a"), "audio");
        Assert.True(await Refresh(p));
        Assert.Equal(["Recording 8", "Recording 7"], view.Notes.OrderDescending());   // only listed
        Assert.Equal(0, platform.HelperStarts);
        Assert.Equal(["Recording 7.m4a", "Recording 8.m4a"], Files());
    });

    [Fact] public void The_refresh_button_leaves_recordings_without_speech_alone() => ui.Run(async () =>
    {
        Note(Dentist, transcript: null);   // named: it stays although nothing is said in it
        settings.AutoTranscribe = true;
        var requests = 0;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HostMessage { Op = "result", Text = "", Model = nameof(SpeechModel.Small) });
        });
        var p = await StartAsync();
        var first = requests;
        Assert.True(first > 0);
        Assert.True(await Refresh(p));
        Assert.Equal(first, requests);
        Assert.Equal([Dentist + ".m4a"], Files());
    });

    [Fact] public void A_click_on_refresh_during_a_sync_runs_right_after_it() => ui.Run(async () =>
    {
        WithDrive();
        platform.Helper = () => Hears("Heard after the sync.");
        var p = await StartAsync();
        var gate = new TaskCompletionSource<string>();
        slowDrive = gate.Task;
        var sync = p.ScanAndProcessAsync();   // Auto-transcribe is off: it only syncs
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        settings.AutoTranscribe = true;
        Assert.True(p.BeginManualRefresh());
        var refresh = p.RefreshNowAsync();
        Assert.False(p.BeginManualRefresh());   // one waiting click is enough
        Assert.False(refresh.IsCompleted);
        gate.SetResult("token");
        await sync;
        await refresh;
        Assert.Equal(2, Files().Length);
    });

    [Fact] public void Switching_Auto_transcribe_off_stops_a_run_at_once() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        settings.AutoTranscribe = true;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => new TaskCompletionSource<HostMessage>().Task);
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress"), "the run transcribes");
        p.TogglePause();
        await run;
        Assert.False(view.AutoTranscribe);
        Assert.False(Saved().AutoTranscribe);
        Assert.Equal("close", view.Strip[^1]);
        Assert.Equal(["Recording 7.m4a"], Files());
        Assert.EndsWith(Strings.Get("ProcessingOff"), view.Header.Status);
    });

    [Fact] public void A_note_chosen_during_a_run_shows_its_waveform_read_from_a_copy() => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentist tomorrow."); Note(Milk, "Buy milk.");
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        settings.AutoTranscribe = true;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => new TaskCompletionSource<HostMessage>().Task);   // the model never answers
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => view.Strip.Contains("progress"), "the run transcribes");
        // The run may rename and rewrite recordings at any time, so the waveform must not hold the recording open: a copy is measured.
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.WavePeaks != null, "the waveform is shown during the run");
        view.SelectedNote = Milk;
        Assert.Null(view.WavePeaks);
        await TestUi.Until(() => view.WavePeaks != null, "the waveform of the next note is shown during the run");
        lock (platform.Lab.Measured) Assert.Equal([(Dentist, true), (Milk, true)], platform.Lab.Measured);
        p.TogglePause();
        await run;
        // After the run, recordings are measured directly again.
        view.SelectedNote = Dentist;
        await TestUi.Until(() => view.WavePeaks != null, "the waveform is shown after the run");
        lock (platform.Lab.Measured) Assert.Equal((Dentist, false), platform.Lab.Measured[^1]);
    });

    // ---- "Retranscribe with a stronger model" ----

    static readonly TranscriptSource ByGroq = new(true, "Groq", "whisper-large-v3");

    /// <summary>A note with a transcript of an online service that nobody edited; "Turbo" is chosen here.</summary>
    void WeakNote(string name, string text)
    {
        settings.AutoTranscribe = settings.RetranscribeStronger = true; settings.WhisperModel = "large-v3-turbo";
        Note(name, text);
        new TranscriptSources(Path.Combine(data, "transcript-sources.json")).Set(
            TranscriptSource.Key(name, TranscriptSources.Md5Of(Path.Combine(folder, name + ".txt"))), ByGroq, dirty: true, asMade: true);
    }

    static IHostLink TurboHears(Func<Task<string>> text) => new HostedModelTests.FakeHost(async (_, _, _) =>
        new HostMessage { Op = "result", Text = await text(), Model = nameof(SpeechModel.LargeV3Turbo) });

    [Fact] public void Notes_of_an_online_service_are_transcribed_again_and_keep_their_title() => ui.Run(async () =>
    {
        var names = Enumerable.Range(10, 7).Select(i => $"2026-12-03 05{i} - Note {i}").ToArray();   // more than one run takes
        foreach (var n in names) WeakNote(n, "Call the dentist " + n);
        settings.WhisperModel = "small";   // not stronger than an online service
        var heard = 0;
        platform.Helper = () => TurboHears(() => { heard++; return Task.FromResult("Call the dentist and ask for a time on Monday."); });
        var p = await StartAsync();
        Assert.Equal(0, heard);

        view.SelectedNote = names[^1];
        view.EditSettings = r => { var s = new SettingsForm(r.Current).Result; s.WhisperModel = "large-v3-turbo"; return s; };
        await p.OpenSettingsAsync(false);
        await TestUi.Until(() => names.All(n => Text(n) == "Call the dentist and ask for a time on Monday."), "all notes are transcribed again");
        Assert.Equal("Call the dentist and ask for a time on Monday.", view.TranscriptText);
        Assert.Equal(names.Order(StringComparer.Ordinal), view.Notes.Order(StringComparer.Ordinal));
        await TestUi.Until(() => view.Header.Status.EndsWith(Strings.Get("Ready")), "the runs are over");
        await p.ScanAndProcessAsync();
        Assert.Equal(names.Length, heard);
    });

    [Theory, InlineData(true, false, false), InlineData(false, true, false), InlineData(true, true, true)]
    public void Nothing_is_transcribed_again_while_the_option_does_not_apply(bool option, bool auto, bool online) => ui.Run(async () =>
    {
        WeakNote(Dentist, "Call the dentist.");
        (settings.RetranscribeStronger, settings.AutoTranscribe, settings.Api.TranscribeEnabled) = (option, auto, online);
        await StartAsync();
        Assert.Equal(0, platform.HelperStarts);
        Assert.Equal("Call the dentist.", Text(Dentist));
    });

    [Fact] public void Cancel_ends_it_until_the_refresh_button() => ui.Run(async () =>
    {
        WeakNote(Dentist, "Call the dentist."); WeakNote(Milk, "Buy milk.");
        var answer = new TaskCompletionSource<string>().Task;   // the first one never comes; the helper stays the same after "Cancel"
        platform.Helper = () => TurboHears(() => answer);
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => platform.HelperStarts == 1, "the first note is being transcribed");
        p.Cancel();
        await run;
        answer = Task.FromResult("The better text.");
        await p.ScanAndProcessAsync();
        Assert.Equal(("Call the dentist.", "Buy milk."), (Text(Dentist), Text(Milk)));
        Assert.True(p.BeginManualRefresh());
        await p.RefreshNowAsync();
        Assert.Equal(("The better text.", "The better text."), (Text(Dentist), Text(Milk)));
    });

    [Fact] public void A_click_on_Re_transcribe_does_not_wait_for_old_notes() => ui.Run(async () =>
    {
        WeakNote(Milk, "Buy milk."); Note(Dentist, "Call the dentist.");
        var first = new TaskCompletionSource<string>();
        platform.Helper = () => TurboHears(() => platform.HelperStarts == 1 && !first.Task.IsCompleted ? first.Task : Task.FromResult("Call the dentist on Monday."));
        var p = Create();
        var run = p.LoadedAsync();
        await TestUi.Until(() => platform.HelperStarts == 1, "the old note is being transcribed");
        view.SelectedNote = Dentist;
        var click = p.RetranscribeSelectedAsync();
        first.TrySetCanceled();
        await run; await click;
        await TestUi.Until(() => Files().Any(f => f.EndsWith(".txt") && Read(f) == "Call the dentist on Monday."), "the clicked note has its new transcript");
        Assert.Equal("Buy milk.", Text(Milk));

        // The note gets its new name just now: a file that was listed may be gone again.
        string? Read(string file) { try { return File.ReadAllText(Path.Combine(folder, file)); } catch (IOException) { return null; } }
    });

    // ---- "Use Cloud for long recordings only", and the online service in the tray ----

    /// <summary>An own transcription server on this computer: answers with <c>Text</c>, or refuses with <c>Status</c>.</summary>
    sealed class CloudServer : IDisposable
    {
        readonly System.Net.HttpListener http = new();
        public readonly string Url;
        public string Text = "Heard by the online service, all of it.";
        public int Status = 200, Requests;
        public Task Gate = Task.CompletedTask;

        public CloudServer()
        {
            var free = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            free.Start();
            Url = $"http://localhost:{((System.Net.IPEndPoint)free.LocalEndpoint).Port}";
            free.Stop();
            http.Prefixes.Add(Url + "/");
            http.Start();
            _ = AnswerAsync();
        }

        async Task AnswerAsync()
        {
            try
            {
                while (true)
                {
                    var c = await http.GetContextAsync();
                    await c.Request.InputStream.CopyToAsync(Stream.Null);
                    Interlocked.Increment(ref Requests);
                    await Gate;
                    c.Response.StatusCode = Status;
                    c.Response.ContentType = "application/json";
                    await c.Response.OutputStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { text = Text, choices = new[] { new { message = new { content = "Title of the service" } } } })));
                    c.Response.Close();
                }
            }
            catch (Exception ex) when (ex is System.Net.HttpListenerException or ObjectDisposedException or InvalidOperationException) { /* the test is over */ }
        }

        public void Dispose() => http.Close();
    }

    CloudServer WithCloud(bool online = true, bool longOnly = false)
    {
        var server = new CloudServer();
        settings.Api.TranscribeEnabled = online;
        settings.Api.LongOnly = longOnly;
        settings.Api.TranscribeProvider = "custom";
        settings.Api.For("custom").Endpoint = server.Url;
        settings.Api.For("custom").TranscribeModel = "whisper-1";
        settings.AutoTranscribe = true;
        settings.FallbackMode = "always";
        return server;
    }

    /// <summary>A new recording of this length.</summary>
    string Recorded(string name, int seconds)
    {
        Note(name, transcript: null);
        platform.Player.Lengths[name] = TimeSpan.FromSeconds(seconds);
        File.SetLastWriteTimeUtc(Path.Combine(folder, name + ".m4a"), DateTime.UtcNow.AddMinutes(-platform.Player.Lengths.Count));   // two files of one moment look the same here
        var before = platform.SoundOf;
        platform.SoundOf = path => Path.GetFileName(path).StartsWith(name, StringComparison.Ordinal) ? new byte[44 + 32000 * seconds] : before?.Invoke(path);
        return name;
    }

    string? TextOf(string start) => Directory.GetFiles(folder, start + "*.txt").Select(File.ReadAllText).SingleOrDefault();

    [Theory, InlineData(false), InlineData(true)]
    public void Only_long_recordings_go_online_and_the_short_ones_stay_here(bool online) => ui.Run(async () =>
    {
        using var cloud = WithCloud(online, longOnly: true);   // the switch alone sends nothing
        platform.Helper = () => Hears("Heard on this computer, word by word.");
        Recorded("2026-11-01 0801", 59); Recorded("2026-11-01 0802", 60);
        await StartAsync();
        Assert.Equal("Heard on this computer, word by word.", TextOf("2026-11-01 0801"));
        Assert.Equal(online ? cloud.Text : "Heard on this computer, word by word.", TextOf("2026-11-01 0802"));
        Assert.Equal(online ? 1 : 0, cloud.Requests);
    });

    [Fact] public void Long_online_transcripts_stay_when_a_stronger_model_goes_over_the_notes() => ui.Run(async () =>
    {
        using var cloud = WithCloud(longOnly: true);
        const string longNote = "2026-11-02 0801 - Long talk", shortNote = "2026-11-02 0802 - Short word";
        WeakNote(longNote, "The long talk of Monday."); WeakNote(shortNote, "The short word of Monday.");
        platform.Player.Lengths[longNote] = TimeSpan.FromMinutes(5);
        platform.Player.Lengths[shortNote] = TimeSpan.FromSeconds(30);
        platform.Helper = () => TurboHears(() => Task.FromResult("The much better text of Monday."));
        await StartAsync();
        Assert.Equal("The long talk of Monday.", Text(longNote));
        Assert.Equal("The much better text of Monday.", Text(shortNote));
        Assert.Equal(0, cloud.Requests);   // and nothing old is sent
    });

    /// <summary>Hidden with "Stay active in the tray" off, and the run of that moment is over.</summary>
    async Task<MainPresenter> HiddenAsync()
    {
        settings.CloseAction = "tray";
        var p = await StartAsync();
        Assert.False(await p.ClosingAsync());
        await TrayIsIdle();
        return p;
    }

    Task TrayIsIdle() => TestUi.Until(() => !platform.Tray.Working && !view.DriveBusy && view.Header.Status.EndsWith(Strings.Get("Ready")), "the run in the tray is over");

    [Fact] public void In_the_tray_the_online_service_goes_on_and_the_audio_edits_follow_in_the_open_window() => ui.Run(async () =>
    {
        using var cloud = WithCloud();
        settings.NormalizeAudio = true; settings.BackupOriginals = true;
        var edited = new List<string>();
        platform.Normalizing = path => { edited.Add(Path.GetFileNameWithoutExtension(path)); File.AppendAllText(path, ", louder"); };
        var p = await HiddenAsync();
        Assert.Equal([Strings.Get("TrayHintCloud")], platform.Tray.Hints);
        Recorded("2026-11-03 0801", 20);
        await p.ScanAndProcessAsync();
        Assert.Equal(cloud.Text, TextOf("2026-11-03 0801"));
        Assert.Empty(edited);
        Assert.Equal(0, platform.HelperStarts);
        var name = Path.GetFileNameWithoutExtension(Assert.Single(Files(), f => f.EndsWith(".txt")));
        await p.ScanAndProcessAsync();   // still hidden: nothing more
        Assert.Empty(edited);

        p.ShowFromTray();
        await TestUi.Until(() => edited.Count > 0 && !view.StripIsOpen(), "the audio edits are made up for");
        Assert.Equal([name], edited);
        Assert.Equal("audio of 2026-11-03 0801, louder", File.ReadAllText(Path.Combine(folder, name + ".m4a")));
        Assert.Equal("audio of 2026-11-03 0801", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(folder, "Backup"), name + ".m4a"))));
        Assert.Equal(cloud.Text, Text(name));
        await p.ScanAndProcessAsync();
        Assert.Single(edited);          // once
        Assert.Equal(1, cloud.Requests);   // and never transcribed again
        Assert.Equal(0, platform.HelperStarts);
    });

    /// <summary>Jotter is open with Drive on, the first sync is over, and the audio edits are switched on.</summary>
    async Task<(MainPresenter P, TakingDrive Drive, List<string> Edited)> WithPhoneAsync()
    {
        WithDrive();
        var taking = new TakingDrive();
        var http = new HttpClient(taking);
        drive = (_, history) => new DriveClient(_ => Task.FromResult("token"), http) { AudioHistory = history };
        settings.AutoTranscribe = true; settings.NormalizeAudio = true; settings.BackupOriginals = true;
        var edited = new List<string>();
        platform.Normalizing = path => { edited.Add(Path.GetFileNameWithoutExtension(path)); File.AppendAllText(path, ", louder"); };
        platform.Helper = () => Hears("Heard on this computer, word by word.");
        taking.PutByPhone("2026-11-20 0801 - From before.m4a", "old audio"); taking.PutByPhone("2026-11-20 0801 - From before.txt", "Old text.");
        var p = await StartAsync();
        await TestUi.Until(() => Files().Length == 2 && !view.DriveBusy, "the first sync is over");
        return (p, taking, edited);
    }

    [Fact] public void A_note_the_phone_finished_without_audio_processing_gets_it_here_and_keeps_its_text() => ui.Run(async () =>
    {
        var (p, taking, edited) = await WithPhoneAsync();
        const string note = "2026-11-21 0801 - From the phone", done = "2026-11-21 0802 - Processed there";
        taking.PutByPhone(note + ".m4a", "phone audio"); taking.PutByPhone(note + ".txt", "The text of the phone.");
        taking.PutByPhone(done + ".m4a", "even audio", "N"); taking.PutByPhone(done + ".txt", "Another text.");
        await p.ScanAndProcessAsync();
        Assert.Equal([note], edited);   // not what the phone processed itself, and not the collection the first sync brought
        Assert.Equal("phone audio, louder", taking.Content(note + ".m4a"));
        Assert.Equal("phone audio", File.ReadAllText(Path.Combine(folder, "Backup", note + ".m4a")));
        Assert.Equal("The text of the phone.", Text(note));
        Assert.Equal("The text of the phone.", taking.Content(note + ".txt"));
        await p.ScanAndProcessAsync();
        Assert.Single(edited);
        Assert.Equal(0, platform.HelperStarts);
    });

    [Fact] public void A_raw_recording_of_the_phone_is_processed_once_also_when_there_was_nothing_to_change() => ui.Run(async () =>
    {
        var (p, taking, edited) = await WithPhoneAsync();
        platform.Normalizing = path => edited.Add(Path.GetFileNameWithoutExtension(path));
        taking.PutByPhone("2026-11-22 0801.m4a", "phone audio");
        await p.ScanAndProcessAsync();
        Assert.Equal(["2026-11-22 0801"], edited);   // before its transcript, like any new recording
        Assert.Equal("Heard on this computer, word by word.", TextOf("2026-11-22 0801"));
        await p.ScanAndProcessAsync();
        Assert.Single(edited);
        Assert.False(File.Exists(Path.Combine(data, "later.json")));
    });

    [Fact] public void A_recording_that_came_raw_while_hidden_and_was_finished_by_the_phone_is_processed_when_Jotter_opens() => ui.Run(async () =>
    {
        settings.CloseAction = "tray";
        var (p, taking, edited) = await WithPhoneAsync();
        Assert.False(await p.ClosingAsync());
        await TrayIsIdle();
        taking.PutByPhone("2026-11-23 0801.m4a", "phone audio");
        await p.ScanAndProcessAsync();
        await TestUi.Until(() => File.Exists(Path.Combine(folder, "2026-11-23 0801.m4a")) && !view.DriveBusy, "the raw recording is here");
        const string note = "2026-11-23 0801 - Named by the phone";
        taking.Rename("2026-11-23 0801.m4a", note + ".m4a"); taking.PutByPhone(note + ".txt", "The text of the phone.");
        await p.ScanAndProcessAsync();
        await TestUi.Until(() => File.Exists(Path.Combine(folder, note + ".txt")) && !view.DriveBusy, "the phone has finished it");
        Assert.Empty(edited);
        p.ShowFromTray();
        await TestUi.Until(() => edited.Count > 0 && !view.StripIsOpen() && !view.DriveBusy, "the audio edits are made up for");
        Assert.Equal([note], edited);
        Assert.Equal("The text of the phone.", Text(note));
    });

    [Fact] public void Audio_that_changed_since_gets_no_edits_later() => ui.Run(async () =>
    {
        using var cloud = WithCloud();
        settings.NormalizeAudio = true;
        var edited = 0;
        platform.Normalizing = _ => edited++;
        var p = await HiddenAsync();
        Recorded("2026-11-04 0801", 20);
        await p.ScanAndProcessAsync();
        File.WriteAllText(Directory.GetFiles(folder, "2026-11-04 0801*.m4a").Single(), "edited on the phone");
        p.ShowFromTray();
        await TestUi.Until(() => !File.Exists(Path.Combine(data, "later.json")), "nothing is left to do");
        await TrayIsIdle();
        Assert.Equal(0, edited);
    });

    [Fact] public void In_the_tray_short_recordings_wait_when_only_long_ones_go_online() => ui.Run(async () =>
    {
        using var cloud = WithCloud(longOnly: true);
        platform.Helper = () => Hears("Heard on this computer, word by word.");
        var p = await HiddenAsync();
        Recorded("2026-11-05 0801", 30); Recorded("2026-11-05 0802", 300);
        await p.ScanAndProcessAsync();
        Assert.Null(TextOf("2026-11-05 0801"));
        Assert.Equal(cloud.Text, TextOf("2026-11-05 0802"));
        Assert.Equal(0, platform.HelperStarts);
        p.ShowFromTray();
        await TestUi.Until(() => TextOf("2026-11-05 0801") != null, "the short one is transcribed in the open window");
        Assert.Equal("Heard on this computer, word by word.", TextOf("2026-11-05 0801"));
        Assert.Equal(1, cloud.Requests);
    });

    [Fact] public void Without_an_online_service_nothing_is_transcribed_in_the_tray() => ui.Run(async () =>
    {
        settings.AutoTranscribe = true;
        var p = await HiddenAsync();
        Assert.Equal([Strings.Get("TrayHint")], platform.Tray.Hints);
        Recorded("2026-11-06 0801", 300);
        await p.ScanAndProcessAsync();
        Assert.Null(TextOf("2026-11-06 0801"));
        Assert.Equal(0, platform.HelperStarts);
    });

    [Theory, InlineData(503), InlineData(401), InlineData(413)]
    public void A_failure_in_the_tray_costs_one_try_and_the_window_takes_it_up(int status) => ui.Run(async () =>
    {
        using var cloud = WithCloud();
        cloud.Status = status;
        platform.Helper = () => Hears("Heard on this computer, word by word.");
        var p = await HiddenAsync();
        var name = Recorded($"2026-11-07 0{status}", 20);
        await p.ScanAndProcessAsync();
        var tried = cloud.Requests;
        Assert.True(tried > 0);
        await p.ScanAndProcessAsync();
        Assert.Equal(tried, cloud.Requests);
        Assert.Null(TextOf(name));
        Assert.Equal(0, platform.HelperStarts);   // the local model does not stand in here
        Assert.False(view.StripIsOpen());

        p.ShowFromTray();
        await TestUi.Until(() => TextOf(name) != null, "the open window transcribes it, with the local model as the settings say");
        Assert.Equal("Heard on this computer, word by word.", TextOf(name));
    });

    [Fact] public void Opened_during_a_run_of_the_tray_the_rest_follows_at_once() => ui.Run(async () =>
    {
        using var cloud = WithCloud(longOnly: true);
        platform.Helper = () => Hears("Heard on this computer, word by word.");
        var p = await HiddenAsync();
        var gate = new TaskCompletionSource();
        cloud.Gate = gate.Task;
        Recorded("2026-11-08 0801", 30); Recorded("2026-11-08 0802", 300);
        var run = p.ScanAndProcessAsync();
        await TestUi.Until(() => cloud.Requests == 1, "the long one is on its way");
        p.ShowFromTray();
        gate.SetResult();
        await run;
        await TestUi.Until(() => TextOf("2026-11-08 0801") != null, "the short one follows without another event");
        Assert.Equal(cloud.Text, TextOf("2026-11-08 0802"));
    });

    [Fact] public void An_AI_title_of_this_computer_follows_in_the_open_window() => ui.Run(async () =>
    {
        using var cloud = WithCloud();
        settings.UseLlm = true;
        platform.Helper = () => new HostedModelTests.FakeHost((r, _, _) => Task.FromResult(new HostMessage { Op = "result", Text = "Online service" }));
        var p = await HiddenAsync();
        Recorded("2026-11-09 0801", 20); Recorded("2026-11-09 0802", 20);
        await p.ScanAndProcessAsync();
        Assert.Equal(0, platform.HelperStarts);
        Assert.Equal(2, Files().Count(f => f.EndsWith(".txt")));
        // One gets a name from the user: that stays.
        foreach (var ext in new[] { ".m4a", ".txt" }) File.Move(Directory.GetFiles(folder, "2026-11-09 0802*" + ext).Single(), Path.Combine(folder, "2026-11-09 0802 - My own name" + ext));
        p.ShowFromTray();
        await TestUi.Until(() => Files().Contains("2026-11-09 0801 - Online service.txt"), "the better title");
        Assert.Contains("2026-11-09 0801 - Online service.m4a", Files());
        Assert.Contains("2026-11-09 0802 - My own name.m4a", Files());
        Assert.Equal(cloud.Text, Text("2026-11-09 0801 - Online service"));
        Assert.Equal(2, cloud.Requests);
    });

    [Theory, InlineData(false), InlineData(true)]
    public void A_title_of_the_online_service_stays_also_with_the_local_AI_switched_on(bool listedBefore) => ui.Run(async () =>
    {
        using var cloud = WithCloud();
        settings.Api.TextEnabled = true;
        settings.Api.TextProvider = "custom";
        settings.Api.For("custom").TextModel = "small";
        settings.UseLlm = true;
        const string name = "2026-11-10 0801 - Title of the service";
        var p = await HiddenAsync();
        Recorded("2026-11-10 0801", 20);
        await p.ScanAndProcessAsync();
        Assert.Contains(name + ".txt", Files());
        Assert.False(File.Exists(Path.Combine(data, "later.json")));
        if (listedBefore)
        {
            // One build noted such titles, for the local AI to make them again when Jotter is opened.
            p.Closed();
            var f = new FileInfo(Path.Combine(folder, name + ".m4a"));
            File.WriteAllText(Path.Combine(data, "later.json"), System.Text.Json.JsonSerializer.Serialize(new[]
                { new { Folder = folder, f.Length, f.LastWriteTimeUtc.Ticks, Edits = false, SimpleName = (string?)null, CloudName = name, Waits = true, FileName = f.Name } }));
            view.IsVisible = true;
            p = await StartAsync();
        }
        else p.ShowFromTray();
        await TrayIsIdle();
        await p.ScanAndProcessAsync();
        Assert.Contains(name + ".m4a", Files());
        Assert.Contains(name + ".txt", Files());
        Assert.Equal(0, platform.HelperStarts);   // so nothing is downloaded either
    });

    // ---- The marks in the list: being worked on, waiting ----

    static NoteStatus? Mark(string name) => NoteRows.Statuses.TryGetValue(name, out var s) ? s : null;

    [Fact] public void The_list_marks_the_recording_in_hand_and_those_that_wait() => ui.Run(async () =>
    {
        const string first = "2026-12-05 0900", second = "2026-12-05 0910";
        Note(Dentist, "Call the dentist."); Note(first, transcript: null); Note(second, transcript: null);
        settings.AutoTranscribe = true;
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var run = Create().LoadedAsync();
        await speaker.Hears(1);
        var (now, next) = Mark(first) == NoteStatus.Working ? (first, second) : (second, first);
        Assert.Equal((NoteStatus.Working, NoteStatus.Waiting, null), (Mark(now), Mark(next), Mark(Dentist)));
        Assert.Equal(Strings.Get("StatusWorking"), NoteRows.StatusTip(now));
        Assert.Equal(Strings.Get("StatusWaiting"), NoteRows.StatusTip(next));

        var drawn = view.RowsRedrawn;
        speaker.Finish("Buy milk on the way home.");
        await speaker.Hears(2);
        Assert.Equal(NoteStatus.Working, Mark(next));
        Assert.Single(NoteRows.Statuses);
        Assert.True(view.RowsRedrawn > drawn);
        speaker.Finish("Water the garden tonight.");
        await run;
        Assert.Empty(NoteRows.Statuses);
    });

    [Fact] public void Finished_notes_that_are_transcribed_again_are_marked_too() => ui.Run(async () =>
    {
        const string first = "2026-12-03 0510 - One", second = "2026-12-03 0511 - Two";
        WeakNote(first, "Call the dentist."); WeakNote(second, "Buy milk.");
        var texts = new List<TaskCompletionSource<string>>();
        platform.Helper = () => TurboHears(() => { texts.Add(new()); return texts[^1].Task; });
        var run = Create().LoadedAsync();
        await TestUi.Until(() => texts.Count == 1, "the first note is transcribed again");
        Assert.Equal([NoteStatus.Waiting, NoteStatus.Working], new[] { Mark(first), Mark(second) }.OfType<NoteStatus>().Order());
        texts[0].SetResult("Call the dentist and ask for a time on Monday.");
        await TestUi.Until(() => texts.Count == 2, "the second note is transcribed again");
        Assert.Equal(NoteStatus.Working, Assert.Single(NoteRows.Statuses).Value);
        texts[1].SetResult("Buy milk and bread.");
        await run;
        await TestUi.Until(() => NoteRows.Statuses.Count == 0, "no note is marked any more");
    });

    [Theory, InlineData(false), InlineData(true)]
    public void A_click_on_Retranscribe_marks_the_note_until_it_is_done_or_cancelled(bool cancel) => ui.Run(async () =>
    {
        Note(Dentist, "Call the dentist."); Note(Milk);
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        Assert.Empty(NoteRows.Statuses);
        await p.RetranscribeSelectedAsync();
        await speaker.Hears(1);
        Assert.Equal((Dentist, NoteStatus.Working), (Assert.Single(NoteRows.Statuses).Key, Mark(Dentist)));
        if (cancel) p.Cancel(); else speaker.Finish("Call the dentist on Monday.");
        await TestUi.Until(() => NoteRows.Statuses.Count == 0, "no note is marked any more");
    });

    // ---- The transcript in the making ----

    /// <summary>A model helper that hands over its text piece by piece, as the test says, and then the whole of it.</summary>
    sealed class Speaker
    {
        public readonly List<HostCallbacks> Calls = new();
        TaskCompletionSource<string> all = new();
        public void Say(string piece, bool first = false) => Calls[^1].TextHeard(piece, first);
        public void Finish(string text) { var done = all; all = new(); done.SetResult(text); }
        public IHostLink Start() => new HostedModelTests.FakeHost(async (r, _, _) => r.Op == "transcribe"
            ? new HostMessage { Op = "result", Text = await all.Task, Model = nameof(SpeechModel.Small) }
            : new HostMessage { Op = "result", Text = "A good title" }, calls => { Calls.Add(calls); return Task.CompletedTask; });
        /// <summary>The recording with this number (from 1) is being heard.</summary>
        public Task Hears(int number) => TestUi.Until(() => Calls.Count >= number, $"recording {number} is being transcribed");
    }

    Task Shows(string? draft) => TestUi.Until(() => view.Draft == draft, $"the draft \"{draft}\", not \"{view.Draft}\"");

    [Fact] public void A_new_recording_shows_its_transcript_while_it_is_made() => ui.Run(async () =>
    {
        const string name = "2026-12-05 0900";
        Note(Dentist, "Call the dentist."); Note(name, transcript: null);
        settings.AutoTranscribe = true;
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var run = Create().LoadedAsync();
        await speaker.Hears(1);
        view.SelectedNote = name;
        Assert.Null(view.Draft);
        speaker.Say(" [Musik] Buy milk", first: true);
        await Shows("Buy milk");
        speaker.Say(" on the way („home“?).");
        await Shows("Buy milk on the way home.");
        // It is only shown: not in the box that can be edited and saved, and nothing is written.
        Assert.Equal("", view.TranscriptText);
        Assert.False(view.TranscriptSaveVisible);
        Assert.Equal(3, Files().Length);

        // It stays with its note, also when more is heard while another one is open.
        view.SelectedNote = Dentist;
        Assert.Null(view.Draft);
        speaker.Say(" And bread.");
        for (var i = 0; i < 5; i++) await Task.Delay(10);
        Assert.Null(view.Draft);
        Assert.Equal("Call the dentist.", view.TranscriptText);
        view.SelectedNote = name;
        Assert.Equal("Buy milk on the way home. And bread.", view.Draft);

        view.DraftOffset = 40;
        speaker.Finish("Buy milk on the way home. And bread.");
        await run;
        Assert.Null(view.Draft);
        Assert.StartsWith(name + " - ", view.SelectedNote);
        Assert.Equal("Buy milk on the way home. And bread.", view.TranscriptText);
        Assert.Equal(40, view.ScrolledTo);   // the place that was being read
        Assert.Equal(view.TranscriptText, Text(view.SelectedNote!));
    });

    [Fact] public void The_next_recording_of_a_run_begins_without_the_text_of_the_last_one() => ui.Run(async () =>
    {
        const string first = "2026-12-05 0900", second = "2026-12-05 0901";
        Note(first, transcript: null); Note(second, transcript: null);
        File.SetLastWriteTime(Path.Combine(folder, first + ".m4a"), DateTime.Now.AddHours(-1));
        settings.AutoTranscribe = true;
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var run = Create().LoadedAsync();
        await speaker.Hears(1);
        view.SelectedNote = second;
        speaker.Say("Text of the first one.", first: true);
        speaker.Finish("Text of the first one.");
        await speaker.Hears(2);
        Assert.DoesNotContain(view.Drafts, d => d != null);
        speaker.Say("Text of the second one.", first: true);
        await Shows("Text of the second one.");
        // The card failed and the recording is heard again from its beginning.
        speaker.Say("Second", first: true);
        await Shows("Second");
        speaker.Finish("Second one.");
        await run;
        Assert.Equal("Second one.", view.TranscriptText);
        Assert.Null(view.Draft);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Re_transcribe_shows_the_draft_and_gives_the_old_transcript_back_when_it_does_not_finish(bool cancel) => ui.Run(async () =>
    {
        Note(Dentist, "The old transcript.");
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await p.RetranscribeSelectedAsync();
        await speaker.Hears(1);
        Assert.Null(view.Draft);   // the old one stays until there is something new to read
        speaker.Say("A new", first: true);
        await Shows("A new");
        Assert.Equal("The old transcript.", view.TranscriptText);
        Assert.Equal("The old transcript.", Text(Dentist));
        if (cancel) p.Cancel(); else speaker.Finish("");   // no speech: an error
        await Shows(null);
        Assert.Equal(Dentist, view.SelectedNote);
        Assert.Equal("The old transcript.", view.TranscriptText);
        Assert.Equal("The old transcript.", Text(Dentist));
        Assert.Null(view.ScrolledTo);
    });

    [Fact] public void Re_transcribe_ends_with_the_new_transcript_at_the_place_being_read() => ui.Run(async () =>
    {
        Note(Dentist, "The old transcript.");
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        await p.RetranscribeSelectedAsync();
        await speaker.Hears(1);
        speaker.Say("A new transcript", first: true);
        await Shows("A new transcript");
        view.DraftOffset = 25;
        speaker.Finish("A new transcript of it.");
        await Shows(null);
        Assert.Equal("A new transcript of it.", view.TranscriptText);
        Assert.Equal("A new transcript of it.", Text(view.SelectedNote!));
        Assert.Equal(25, view.ScrolledTo);
    });

    [Fact] public void A_draft_never_covers_text_that_is_being_typed() => ui.Run(async () =>
    {
        const string name = "2026-12-05 0900";
        Note(name, transcript: null);
        settings.AutoTranscribe = true;
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var p = Create();
        var run = p.LoadedAsync();
        await speaker.Hears(1);
        view.SelectedNote = name;
        view.Type("My own words.");
        speaker.Say("Buy milk", first: true);
        for (var i = 0; i < 5; i++) await Task.Delay(10);
        Assert.Null(view.Draft);
        Assert.Equal("My own words.", view.TranscriptText);
        p.TogglePause();
        await run;
        Assert.Equal("My own words.", view.TranscriptText);
    });

    [Fact] public void In_a_run_that_makes_all_titles_last_the_draft_stays_until_the_transcript_is_written() => ui.Run(async () =>
    {
        const string first = "2026-12-05 0900", second = "2026-12-05 0901";
        Note(first, transcript: null); Note(second, transcript: null);
        File.SetLastWriteTime(Path.Combine(folder, first + ".m4a"), DateTime.Now.AddHours(-1));
        settings.AutoTranscribe = true; settings.UseLlm = true; settings.WhisperDevice = "gpu";
        platform.Gpu = new GpuInfo("NVIDIA GeForce GTX 970", 4096);
        var speaker = new Speaker();
        platform.Helper = speaker.Start;
        var run = Create().LoadedAsync();
        await speaker.Hears(1);
        view.SelectedNote = first;
        speaker.Say("Text of the first one.", first: true);
        await Shows("Text of the first one.");
        speaker.Finish("Text of the first one.");
        await speaker.Hears(2);
        await Task.Delay(50);
        Assert.Equal("Text of the first one.", view.Draft);   // no title yet, so nothing is written
        Assert.Equal(2, Files().Length);
        speaker.Finish("Text of the second one.");
        await run;
        Assert.Null(view.Draft);
        Assert.Equal("Text of the first one.", view.TranscriptText);
        Assert.Equal(4, Files().Length);
    });

    // ---- Window, tray and settings ----

    [Fact] public void Closing_hides_in_the_tray_when_that_is_chosen_and_says_so_once() => ui.Run(async () =>
    {
        settings.CloseAction = "tray";
        var p = await StartAsync();
        Assert.False(await p.ClosingAsync());
        Assert.False(view.IsVisible);
        Assert.Equal([Strings.Get("TrayHint")], platform.Tray.Hints);
        p.ShowFromTray();
        Assert.True(view.IsVisible);
        Assert.False(await p.ClosingAsync());
        Assert.Single(platform.Tray.Hints);
        // "Exit" in the tray menu closes for good.
        platform.Tray.Menu[^1].Click();
        Assert.True(view.Closed);
        Assert.True(await p.ClosingAsync());
    });

    [Fact] public void Without_a_tray_icon_the_window_never_hides() => ui.Run(async () =>
    {
        settings.CloseAction = "tray";
        platform.Tray.IsVisible = false;
        var p = await StartAsync();
        Assert.True(await p.ClosingAsync());
        Assert.True(view.IsVisible);
    });

    [Fact] public void A_note_that_arrives_while_hidden_lights_the_tray_dot() => ui.Run(async () =>
    {
        settings.CloseAction = "tray";
        Note(Dentist);
        var p = await StartAsync();
        await p.ClosingAsync();
        Note(Milk);
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();
        Assert.True(platform.Tray.Badge);
        p.ShowFromTray();
        Assert.False(platform.Tray.Badge);
        Assert.Equal(1, view.Unread);   // still new until it is opened
        // Hidden again: that note is no news any more, the next one is.
        await p.ClosingAsync();
        Assert.False(platform.Tray.Badge);
        Note("2026-12-05 0711 - Another one");
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();
        Assert.True(platform.Tray.Badge);
    });

    [Fact] public void The_tray_dot_goes_out_once_the_new_notes_are_read_on_another_device() => ui.Run(async () =>
    {
        settings.CloseAction = "tray";
        WithDrive();
        settings.Drive.PollTrayMinutes = 5;   // not the 2 minutes of the look at the folder: the test tells the timers apart by their time
        var taking = new TakingDrive();
        var http = new HttpClient(taking);
        drive = (_, history) => new DriveClient(_ => Task.FromResult("token"), http) { AudioHistory = history };
        Note(Dentist);
        var p = await StartAsync();
        await p.ClosingAsync();
        Note(Milk);
        Note("2026-12-05 0711 - Another one");
        async Task Sync()
        {
            var before = view.DriveSyncs;
            ui.Timer(TimeSpan.FromMinutes(settings.Drive.PollTrayMinutes)).Fire();
            await SyncedAfter(before);
        }
        await Sync();
        Assert.True(platform.Tray.Badge);
        Assert.StartsWith(Strings.Get("TrayNewNotes"), platform.Tray.Tooltip);
        taking.MarkRead(Milk);
        await Sync();
        Assert.True(platform.Tray.Badge);    // one is still unread
        taking.MarkRead("2026-12-05 0711 - Another one");
        await Sync();
        Assert.False(platform.Tray.Badge);
        Assert.False(view.IsVisible);
        Assert.Equal("Jotter", platform.Tray.Tooltip);
    });

    [Fact] public void The_tray_dot_goes_out_when_the_new_note_is_deleted_elsewhere() => ui.Run(async () =>
    {
        settings.CloseAction = "tray";
        Note(Dentist);
        var p = await StartAsync();
        await p.ClosingAsync();
        Note(Milk);
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();
        Assert.True(platform.Tray.Badge);
        File.Delete(Path.Combine(folder, Milk + ".m4a"));
        File.Delete(Path.Combine(folder, Milk + ".txt"));
        ui.Timer(TimeSpan.FromSeconds(15)).Fire();
        Assert.False(platform.Tray.Badge);
    });

    [Fact] public void A_recording_transcribed_in_the_tray_lights_the_dot_and_one_without_speech_does_not() => ui.Run(async () =>
    {
        settings.CloseAction = "background"; settings.AutoTranscribe = true;
        Note(Dentist);
        var text = "";
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => Task.FromResult(new HostMessage { Op = "result", Text = text, Model = nameof(SpeechModel.Small) }));
        var p = await StartAsync();
        await p.ClosingAsync();
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        await p.ScanAndProcessAsync();
        await TestUi.Until(() => Files().Length == 2, "the silent recording is gone");
        Assert.False(platform.Tray.Badge);
        text = "Buy milk on the way home.";
        File.WriteAllText(Path.Combine(folder, "Recording 8.m4a"), "audio");
        await p.ScanAndProcessAsync();
        await TestUi.Until(() => Files().Length == 4, "the recording has its transcript");
        Assert.True(platform.Tray.Badge);
    });

    [Fact] public void The_tray_icon_shows_work_and_its_count_until_the_run_is_stopped() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        File.WriteAllText(Path.Combine(folder, "Recording 8.m4a"), "audio");
        settings.AutoTranscribe = true;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => new TaskCompletionSource<HostMessage>().Task);
        var p = Create();
        Assert.False(platform.Tray.Working);
        Assert.Equal("Jotter", platform.Tray.Tooltip);
        var run = p.LoadedAsync();
        await TestUi.Until(() => platform.Tray.Tooltip == "Jotter - " + Strings.Get("TrayWorkingCount", 1, 2), "the tooltip counts the recordings");
        Assert.True(platform.Tray.Working);
        p.TogglePause();   // Auto-transcribe off
        await run;
        await TestUi.Until(() => !platform.Tray.Working, "the tray icon is back to normal");
        Assert.Equal("Jotter", platform.Tray.Tooltip);
        Assert.Equal([true, false], platform.Tray.WorkingLog);
    });

    [Fact] public void The_tray_icon_is_back_to_normal_after_a_failed_run_and_after_Cancel() => ui.Run(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "Recording 7.m4a"), "audio");
        settings.AutoTranscribe = true;
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, die) => { die(); return new TaskCompletionSource<HostMessage>().Task; });
        var p = await StartAsync();
        Assert.StartsWith("problem: ", view.Strip[^1]);
        await TestUi.Until(() => platform.Tray.WorkingLog.Count == 2, "the tray icon showed the work and its end");
        Assert.False(platform.Tray.Working);
        Assert.Equal("Jotter", platform.Tray.Tooltip);

        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => new TaskCompletionSource<HostMessage>().Task);
        p.Retry();
        await TestUi.Until(() => platform.Tray.Working && view.StripCancellable, "the retried run works");
        Assert.Equal("Jotter - " + Strings.Get("TrayWorking"), platform.Tray.Tooltip);   // one recording: no count
        p.Cancel();
        await TestUi.Until(() => !platform.Tray.Working, "the tray icon is back to normal after Cancel");
    });

    [Fact] public void Work_started_by_a_click_shows_in_the_tray_with_its_own_text() => ui.Run(async () =>
    {
        Note(Dentist);
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => new TaskCompletionSource<HostMessage>().Task);
        var p = await StartAsync();   // Auto-transcribe is off: only the click works
        view.SelectedNote = Dentist;
        var run = p.RetranscribeSelectedAsync();
        await TestUi.Until(() => platform.Tray.Working && platform.Tray.Tooltip == "Jotter - " + Strings.Get("TrayRetranscribe"), "the tray shows the clicked work");
        p.Cancel();
        await TestUi.Until(() => !platform.Tray.Working, "the tray icon is back to normal");
        Assert.Equal("Jotter", platform.Tray.Tooltip);
    });

    [Fact] public void A_run_that_finds_nothing_to_process_leaves_the_tray_icon_alone() => ui.Run(async () =>
    {
        Note(Dentist);
        settings.AutoTranscribe = true;
        var p = await StartAsync();
        await p.ScanAndProcessAsync();
        await Task.Yield();
        Assert.Empty(platform.Tray.WorkingLog);
    });

    [Fact] public void The_tray_menu_switches_Auto_transcribe() => ui.Run(async () =>
    {
        await StartAsync();
        var item = platform.Tray.Menu.Single(i => i.Text == Strings.Get("AutoTranscribe"));
        Assert.False(item.Checked);
        item.Click();
        Assert.True(view.AutoTranscribe);
        Assert.True(platform.Tray.Menu.Single(i => i.Text == Strings.Get("AutoTranscribe")).Checked);
        Assert.True(Saved().AutoTranscribe);
    });

    [Fact] public void Another_folder_in_the_settings_shows_its_notes() => ui.Run(async () =>
    {
        Note(Dentist);
        var other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
        File.WriteAllText(Path.Combine(other, Milk + ".m4a"), "audio");
        var p = await StartAsync();
        view.SelectedNote = Dentist;
        view.EditSettings = request =>
        {
            var changed = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(request.Current))!;
            changed.Folder = other; changed.Theme = "light";
            return changed;
        };
        await p.OpenSettingsAsync(false);
        await TestUi.Until(() => view.Notes.SequenceEqual([Milk]), "the other folder is listed");
        Assert.Null(view.SelectedNote);
        Assert.Equal("", view.TranscriptText);
        Assert.Equal(other, view.Header.Folder);
        Assert.Equal("light", view.Theme);
        Assert.Equal(other, Saved().Folder);
    });

    [Fact] public void The_benchmark_waits_for_no_run_and_holds_the_next_one_back() => ui.Run(async () =>
    {
        Note(Dentist);
        settings.WhisperDevice = "cpu";
        var p = await StartAsync();
        RunBenchmark? benchmark = null;
        view.EditSettings = r => { benchmark = r.Benchmark; return null; };
        await p.OpenSettingsAsync(false);
        var models = Directory.CreateDirectory(Path.Combine(data, "models")).FullName;
        using (var f = File.Create(Path.Combine(models, WhisperTranscriber.FileName(SpeechModel.Tiny)))) f.SetLength(WhisperTranscriber.MinBytes(SpeechModel.Tiny));

        var hearing = new TaskCompletionSource<HostMessage>();
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => hearing.Task);
        var steps = new List<BenchmarkState>();
        Task<bool> Go(CancellationToken ct = default) => benchmark!(WhisperModels.All, [WhisperDevice.Cpu], (_, _, r) => steps.Add(r.State), ct);
        var first = Go();
        await TestUi.Until(() => steps.Contains(BenchmarkState.Running), "the model is measured");
        Assert.True(platform.Tray.Working);
        Assert.False(await Go());                       // one at a time
        await p.ScanAndProcessAsync();                  // a run does not start next to it
        Assert.Equal(1, platform.HelperStarts);
        hearing.SetResult(new() { Op = "result", Text = "Der Amazonas ist breit.", Model = nameof(SpeechModel.Tiny) });
        Assert.True(await first);
        Assert.Equal(BenchmarkState.Done, steps[^1]);
        await TestUi.Until(() => !platform.Tray.Working, "the tray rests again");

        hearing = new();
        using var cancel = new CancellationTokenSource();
        var second = Go(cancel.Token);
        await TestUi.Until(() => platform.HelperStarts == 2, "it is measured again");
        cancel.Cancel();
        Assert.True(await second);
        Assert.Equal(1, steps.Count(s => s == BenchmarkState.Done));
    });

    [Fact] public void What_was_changed_during_the_benchmark_goes_to_Drive_at_its_end() => ui.Run(async () =>
    {
        Note(Dentist);
        WithDrive();
        settings.WhisperDevice = "cpu";
        var p = await StartAsync();
        RunBenchmark? benchmark = null;
        view.EditSettings = r => { benchmark = r.Benchmark; return null; };
        await p.OpenSettingsAsync(false);
        await TestUi.Until(() => !view.DriveBusy && !platform.Tray.Working, "nothing runs");
        var models = Directory.CreateDirectory(Path.Combine(data, "models")).FullName;
        using (var f = File.Create(Path.Combine(models, WhisperTranscriber.FileName(SpeechModel.Tiny)))) f.SetLength(WhisperTranscriber.MinBytes(SpeechModel.Tiny));
        var hearing = new TaskCompletionSource<HostMessage>();
        platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => hearing.Task);
        var steps = new List<BenchmarkState>();
        var run = benchmark!(WhisperModels.All, [WhisperDevice.Cpu], (_, _, r) => steps.Add(r.State), default);
        await TestUi.Until(() => steps.Contains(BenchmarkState.Running), "the model is measured");
        var before = view.DriveSyncs;
        await p.DeleteRowAsync(Dentist);
        UndoIsOver();
        Assert.Equal(before, view.DriveSyncs);          // not next to the benchmark
        hearing.SetResult(new() { Op = "result", Text = "Der Amazonas ist breit.", Model = nameof(SpeechModel.Tiny) });
        Assert.True(await run);
        await SyncedAfter(before);
    });

    [Fact] public void Cancelled_settings_change_nothing() => ui.Run(async () =>
    {
        Note(Dentist);
        var p = await StartAsync();
        await p.OpenSettingsAsync(false);
        Assert.Equal([Dentist], view.Notes);
        Assert.False(File.Exists(Path.Combine(data, "settings.json")));
    });

    [Fact] public void The_folder_symbol_opens_the_folder_or_asks_for_one() => ui.Run(async () =>
    {
        settings.Folder = "";
        var p = await StartAsync();
        Note(Dentist);
        view.PickedFolder = folder;
        p.OpenFolder();   // no folder yet: the dialog to choose one
        await TestUi.Until(() => view.Notes.SequenceEqual([Dentist]), "the chosen folder is listed");
        Assert.Equal(folder, Saved().Folder);
        p.OpenFolder();
        Assert.Equal([folder], platform.Opened);
    });

    [Fact] public void The_Google_Docs_option_is_synced_right_away_and_a_newer_one_from_another_device_stays() => ui.Run(async () =>
    {
        WithDrive();
        settings.Drive.DocsAt = 7;
        var p = await StartAsync();
        Settings Edit(SettingsRequest request, bool docs, long at)
        {
            var changed = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(request.Current))!;
            (changed.Drive.Docs, changed.Drive.DocsAt) = (docs, at);
            return changed;
        }
        var before = view.DriveSyncs;
        view.EditSettings = r => Edit(r, true, 9);
        await p.OpenSettingsAsync(false);
        await SyncedAfter(before);
        Assert.Equal((true, 9L), (Saved().Drive.Docs, Saved().Drive.DocsAt));
        view.EditSettings = r => Edit(r, false, 8);   // the dialog was opened before a sync took over the option of time 9
        await p.OpenSettingsAsync(false);
        Assert.Equal((true, 9L), (Saved().Drive.Docs, Saved().Drive.DocsAt));
    });

    [Fact] public void Only_a_change_in_the_dialog_makes_the_Google_Docs_option_newer()
    {
        var form = new DriveForm(new DriveSettings { DocsAt = 5 }, folder, _ => { });
        form.Docs = false;
        Assert.Equal(5, form.Result.DocsAt);
        form.Docs = true;
        Assert.True(form.Result.Docs && form.Result.DocsAt > 5);
        form.Docs = false;
        Assert.Equal(5, form.Result.DocsAt);
    }

    [Fact] public void Deleting_the_Google_Docs_is_only_kept_for_the_folder_it_was_asked_for()
    {
        DriveSettings Drive(bool docs) => new() { Enabled = true, RefreshTokenProtected = "token", TokenClientId = "c", FolderId = "folder", Docs = docs, DocsAt = 5 };
        var form = new DriveForm(Drive(true), folder, _ => { });
        Assert.True(form.AsksAboutDocs(true));
        Assert.False(form.AsksAboutDocs(false));   // Drive is switched off as well
        Assert.False(new DriveForm(Drive(false), folder, _ => { }).AsksAboutDocs(true));   // was off before
        form.TrashDocs = true;
        form.Docs = false;
        Assert.True(form.Result.DocsTrash && form.Result.DocsAt > 5);
        form.Docs = true;
        Assert.False(form.Result.DocsTrash);
        form.Result.FolderId = "";   // signed out
        form.Docs = false;
        Assert.False(form.Result.DocsTrash);
        Assert.False(form.AsksAboutDocs(true));

        var waiting = Drive(false);
        waiting.DocsTrash = true;   // offline since: another visit to the dialog does not lose it
        var later = new DriveForm(waiting, folder, _ => { });
        later.Docs = false;
        Assert.True(later.Result.DocsTrash);
    }

    // ---- Delete old recordings ----

    const string Ancient = "2020-01-05 0900 - Ancient", Ancient2 = "2020-02-05 0900 - Ancient too";

    Func<SettingsRequest, Settings?> SwitchDeleteOld(bool on, int value = 1, string unit = "years") => request =>
    {
        var changed = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(request.Current))!;
        changed.DeleteOld = on; changed.DeleteOldValue = value; changed.DeleteOldUnit = unit;
        return changed;
    };

    [Fact] public void Switching_delete_old_on_asks_with_the_number_and_then_removes_them() => ui.Run(async () =>
    {
        Note(Ancient); Note(Ancient2); Note(Milk);
        var recent = DateTime.Now.AddHours(-2).ToString("yyyy-MM-dd HHmm") + " - Recent";
        Note(recent);
        var p = await StartAsync();
        Assert.Contains(Ancient, view.Notes);                 // off by default: the start removes nothing
        view.SelectedNote = Ancient;                           // open, but nothing in work: it goes too
        await p.ToggleStarAsync(Milk);                         // recorded in 2026, old for a one-day period only
        view.EditSettings = SwitchDeleteOld(true, 1, "days");
        await p.OpenSettingsAsync(false);
        await TestUi.Until(() => view.Notes.SequenceEqual([recent, Milk]) || view.Notes.SequenceEqual([Milk, recent]), "the old recordings are gone");
        var question = Assert.Single(view.Confirmed);
        Assert.Contains("2 ", question);
        Assert.Contains("1 ", question.Split('\n')[^1]);       // the starred one is named as kept
        Assert.True(Saved().DeleteOld);
        Assert.True(Saved().DeleteOldAt > 0);
        Assert.True(File.Exists(Path.Combine(folder, Milk + ".m4a")));
    });

    [Fact] public void Cancelling_the_question_keeps_delete_old_off_and_every_recording() => ui.Run(async () =>
    {
        Note(Ancient); Note(Milk);
        var p = await StartAsync();
        view.Confirm = (false, false);
        view.EditSettings = SwitchDeleteOld(true);
        await p.OpenSettingsAsync(false);
        Assert.Single(view.Confirmed);
        Assert.False(Saved().DeleteOld);
        Assert.Equal(0, Saved().DeleteOldAt);
        Assert.Contains(Ancient, view.Notes);
    });

    [Fact] public void A_longer_period_and_switching_off_do_not_ask() => ui.Run(async () =>
    {
        Note(Milk);
        settings.DeleteOld = true; settings.DeleteOldValue = 2; settings.DeleteOldUnit = "years"; settings.DeleteOldAt = 5;
        var p = await StartAsync();
        view.EditSettings = SwitchDeleteOld(true, 3, "years");
        await p.OpenSettingsAsync(false);
        view.EditSettings = SwitchDeleteOld(false, 3, "years");
        await p.OpenSettingsAsync(false);
        Assert.Empty(view.Confirmed);
        Assert.False(Saved().DeleteOld);
        Assert.Equal(3, Saved().DeleteOldValue);
    });

    [Fact] public void With_delete_old_on_the_start_removes_old_recordings_but_not_the_starred_one() => ui.Run(async () =>
    {
        Note(Ancient); Note(Ancient2); Note(Milk);
        settings.DeleteOld = true; settings.DeleteOldValue = 3; settings.DeleteOldUnit = "years"; settings.DeleteOldAt = 5;
        new Stars(Path.Combine(data, "stars.json")).Set(Ancient2, true);
        await StartAsync();
        await TestUi.Until(() => !view.Notes.Contains(Ancient), "the old recording is gone");
        Assert.Contains(Ancient2, view.Notes);
        Assert.Contains(Milk, view.Notes);
        Assert.Empty(view.Confirmed);
    });

    [Fact] public void An_old_recording_goes_without_ever_getting_its_transcript() => ui.Run(async () =>
    {
        const string raw = "2020-03-05 0900", untitledNew = "2026-12-24 0900";
        Note(raw, transcript: null); Note(Ancient, transcript: null); Note(untitledNew, transcript: null);
        settings.DeleteOld = true; settings.DeleteOldValue = 3; settings.DeleteOldUnit = "years"; settings.DeleteOldAt = 5;
        await StartAsync();
        await TestUi.Until(() => !view.Notes.Contains(raw) && !view.Notes.Contains(Ancient), "the old recordings are gone");
        Assert.Contains(untitledNew, view.Notes);
        Assert.False(File.Exists(Path.Combine(folder, raw + ".txt")));
    });

    [Fact] public void With_Drive_out_of_reach_nothing_is_removed() => ui.Run(async () =>
    {
        Note(Ancient);
        WithDrive();
        settings.DeleteOld = true; settings.DeleteOldValue = 1; settings.DeleteOldUnit = "years"; settings.DeleteOldAt = 5;
        Note(Milk);
        var p = await StartAsync();
        var before = view.DriveSyncs;
        view.SelectedNote = Milk;
        view.Type("Buy oat milk.");
        Assert.True(p.SaveTranscriptEdit());                   // any sync: it fails, so the stars may be out of date
        await SyncedAfter(before);
        Assert.Contains(Ancient, view.Notes);
        Assert.True(File.Exists(Path.Combine(folder, Ancient + ".m4a")));
    });
}
