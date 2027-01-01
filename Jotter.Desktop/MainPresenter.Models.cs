using Jotter.Core;
using Jotter.Local;

namespace Jotter.Desktop;

// The backends of a run: the local models (kept loaded across runs, released when idle) and the online services in front of them.
public sealed partial class MainPresenter
{
    readonly string ModelsDir;

    /// <summary>Everything a run needs. Local models load lazily; API backends (if enabled) wrap them and fall back to them with a warning.</summary>
    sealed class Services : IAsyncDisposable
    {
        public NoteProcessor Proc = null!;
        public HostedTranscriber Whisper = null!;
        public HostedLlm? Llm;
        /// <summary>The models take turns on the card: a run makes all transcripts first, then all titles.</summary>
        public bool Collect;
        public readonly List<string> Warnings = [];
        /// <summary>What made the transcript that was heard last.</summary>
        public Func<TranscriptSource?> UsedBy = () => null;
        public TranscriptSource? Used => UsedBy();
        // Whisper and the AI model are shared between runs (see CreateServices) and are not disposed with the run.
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // The loaded models live across runs: loading takes seconds (Whisper) to much longer (AI model), so a run reuses them.
    HostedTranscriber? whisperCache; string? whisperKey;
    HostedLlm? llmCache;
    HostLauncher Helper => platform.ModelHelper;
    Action<string>? currentWarn;
    bool modelLoadBlocked;

    void DisposeModels()
    {
        var w = whisperCache; var l = llmCache;
        whisperCache = null; whisperKey = null; llmCache = null;
        try { w?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); } catch (Exception ex) { Log.Error("Releasing the speech model failed", ex); }
        try { l?.Dispose(); } catch (Exception ex) { Log.Error("Releasing the AI model failed", ex); }
    }

    // Loaded models hold gigabytes of (video) memory that games and other programs need, so they are released when idle.
    static readonly TimeSpan ModelIdleTime = TimeSpan.FromMinutes(5);
    IUiTimer? releaseTimer;

    /// <summary>Hidden in the tray with nothing to do in the background: no new work is expected, so nothing has to stay loaded.</summary>
    bool ReleaseAtOnce => !IsVisible && settings.CloseAction != "background";

    /// <summary>
    /// Called when a run ends and when the window is hidden. A running countdown is left alone: the Drive syncs every two
    /// minutes are runs too and must not keep the models loaded forever.
    /// </summary>
    void ScheduleModelRelease()
    {
        if (whisperCache == null && llmCache == null) return;
        if (ReleaseAtOnce && !scanning) { ReleaseIdleModels(); return; }
        if (releaseTimer == null)
        {
            releaseTimer = ui.CreateTimer(ModelIdleTime);
            releaseTimer.Tick += (_, _) => ReleaseIdleModels();
        }
        if (!releaseTimer.IsEnabled) releaseTimer.Start();
    }

    /// <summary>Frees the models on a worker thread. Never during real work: the timer then fires again later.</summary>
    void ReleaseIdleModels()
    {
        if (scanning && !syncOnly) return;
        releaseTimer?.Stop();
        var w = whisperCache; var l = llmCache;
        if (w == null && l == null) return;
        whisperCache = null; whisperKey = null; llmCache = null;
        Log.Info("Releasing the local models (idle)");
        _ = Task.Run(async () =>
        {
            try { if (w != null) await w.DisposeAsync(); } catch (Exception ex) { Log.Error("Releasing the speech model failed", ex); }
            try { l?.Dispose(); } catch (Exception ex) { Log.Error("Releasing the AI model failed", ex); }
        });
    }

    /// <summary>Asks before the local model replaces a failed online backend. Runs on the UI thread.</summary>
    Task<bool> AskFallback(string task, string error)
    {
        var tcs = new TaskCompletionSource<bool>();
        ui.Post(async () =>
        {
            view.ShowWindow(activate: false);
            var name = Strings.Get(task == "text" ? "FallbackTaskText" : "FallbackTaskTranscription");
            var yes = CloudFailures.NoGeminiCredit(error)
                ? await view.ShowGeminiCreditAsync(Strings.Get("GeminiCreditAsk", name))
                : await view.AskAsync(Strings.Get("FallbackQuestion", name, error), Ask.YesNo) == Answer.Yes;
            tcs.SetResult(yes);
        });
        return tcs.Task;
    }

    bool creditTold;

    /// <summary>
    /// The settings already say whether the local model stands in, so nothing is asked. But an empty Google account does not pass
    /// by itself: it is explained, once per start of Jotter. The run does not wait for it.
    /// </summary>
    Task<bool> FallbackBySetting(bool allowed, string error)
    {
        if (CloudFailures.NoGeminiCredit(error))
            ui.Post(async () =>
            {
                if (creditTold) return;
                creditTold = true;
                view.ShowWindow(activate: false);
                await view.ShowGeminiCreditAsync(null);
            });
        return Task.FromResult(allowed);
    }

    /// <summary>An error or warning as the strip shows it: an empty Google account in plain words instead of Google's answer.</summary>
    static string Plain(string message) => CloudFailures.NoGeminiCredit(message) ? Strings.Get("GeminiCreditTitle") : message;

    /// <summary>An error for the user: a mistake in Jotter itself by its kind and place, because its message ("Object reference not set...") says nothing.</summary>
    static string Said(Exception ex) => ex is NoteInUseException ? Strings.Get("NoteChanged") : ProgramError.Describe(ex) is { } where ? Strings.Get("ProgramError", where) : ex.Message;

    /// <summary>Asks whether a damaged/unloadable model file may be deleted and downloaded again. Runs on the UI thread.</summary>
    Task<bool> AskRepair(string path, string reason)
    {
        var tcs = new TaskCompletionSource<bool>();
        ui.Post(async () =>
        {
            view.ShowWindow(activate: false);
            var yes = await view.AskAsync(Strings.Get("RepairQuestion", path, reason), Ask.YesNo) == Answer.Yes;
            Log.Info($"Repair question for {path}: {(yes ? "yes, delete and download again" : "no")}");
            tcs.SetResult(yes);
        });
        return tcs.Task;
    }

    /// <summary>The graphics card of this computer; null if nothing can be read.</summary>
    readonly GpuInfo? Gpu;

    /// <summary>
    /// The model and device the settings lead to on this PC. <c>CpuModel</c> is the smaller model to fall back to when
    /// "Automatic" has to use the CPU; null when there is no such fallback (a model or device chosen by the user).
    /// </summary>
    (string Model, WhisperDevice Device, string? CpuModel) PlannedWhisper()
    {
        var device = settings.WhisperDevice switch { "gpu" => WhisperDevice.Gpu, "cpu" => WhisperDevice.Cpu, _ => WhisperDevice.Auto };
        if (device == WhisperDevice.Auto && platform.GpuBackend.PreferCpu(Gpu))
            device = WhisperDevice.Cpu;   // old or small cards: CPU is the reliable default (the user can still force the GPU in the settings)
        if (settings.WhisperModel != "auto") return (settings.WhisperModel, device, null);
        var model = WhisperModels.Recommend(Gpu?.Name, Gpu?.VramMb);
        if (device == WhisperDevice.Cpu) return (WhisperModels.ForCpu(model), device, null);
        var small = WhisperModels.ForCpu(model);
        return (model, device, device == WhisperDevice.Auto && small != model ? small : null);
    }

    /// <summary>For the "Local models" window: the models the current settings use, and whether a run is going on right now.</summary>
    (ISet<string> Used, bool Busy) ModelUse()
    {
        var (model, _, cpuModel) = PlannedWhisper();
        var api = settings.Api;
        return (ModelManager.Used(model, cpuModel, settings.UseLlm, api.TranscribesAll, api.TextEnabled, settings.FallbackMode), scanning);
    }

    /// <summary>
    /// "Benchmark" in the settings: counts as a run, so nothing else uses the models meanwhile, and recordings that come in wait
    /// for its end. Leaving it out while recordings are processed keeps it from slowing those down.
    /// </summary>
    async Task<bool> BenchmarkAsync(IReadOnlyList<WhisperModelInfo> models, IReadOnlyList<WhisperDevice> devices,
        Action<WhisperModelInfo, WhisperDevice, BenchmarkResult> report, CancellationToken ct)
    {
        if (quitting || Ending || Recording || recordBusy || (scanning && !await ReadyForActionAsync())) return false;
        using var cts = runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);   // closing Jotter ends it too; first, as in ScanAndProcessAsync
        scanning = true;
        trayWork = "TrayBenchmark";
        StatusKey = "Working"; SetStatus("");
        try
        {
            DisposeModels();   // a loaded model would take the room of the ones to measure
            var token = cts.Token;
            var benchmark = new SpeechBenchmark(Helper, platform.GpuBackend, Gpu, ModelsDir);
            await Task.Run(() => benchmark.RunAsync(models, devices, (m, d, r) => ui.Post(() => report(m, d, r)), token));
        }
        catch (OperationCanceledException) { Log.Info("Benchmark cancelled"); }
        finally
        {
            runCts = null; scanning = false;
            SetReady();
        }
        _ = SyncWantedAsync();
        return true;
    }

    void CloudFailed(bool text) => ui.Post(() => { lights.MarkCloudFailed(text); UpdateLights(); });

    /// <param name="onlineOnly">No local speech model in place of the online service, and no questions (<see cref="RedoOnlineAsync"/>).</param>
    /// <param name="waiting">How many notes of this run get a title: with many, "Automatic" may put the text model on a small card.</param>
    /// <param name="finishLater">For new recordings in the tray: no audio edits now, they are noted for later (<see cref="LaterWork"/>). With <paramref name="onlineOnly"/>.</param>
    /// <param name="localSpeech">The local speech model for every recording, whatever goes online otherwise (<see cref="RedoStrongerAsync"/>).</param>
    Services CreateServices(bool onlineOnly = false, int waiting = 1, bool localSpeech = false, bool finishLater = false)
    {
        longOnline = onlineOnly;
        releaseTimer?.Stop();   // the models are about to be used: the idle time starts again after this run
        var s = new Services();
        void Warn(string w) { lock (s.Warnings) if (!s.Warnings.Contains(w)) s.Warnings.Add(w); }
        currentWarn = Warn;
        var (modelId, device, cpuModel) = PlannedWhisper();
        var autoDevice = settings.WhisperDevice == "auto";
        if (autoDevice && device == WhisperDevice.Cpu)
        {
            Log.Info("Graphics card is old or has less than 6 GB: using the CPU for transcription (setting 'Graphics card only' overrides this)");
        }
        Log.Info($"Whisper model: {modelId} (setting '{settings.WhisperModel}'), device setting: {device}, GPU: {(Gpu == null ? "unknown" : Gpu.Name + ", " + Gpu.VramMb + " MB")}");
        plannedGpu = device != WhisperDevice.Cpu;
        var key = $"{modelId}|{device}|{settings.SpeechLanguage}|{cpuModel}";
        if (whisperCache != null && (whisperKey != key || whisperCache.Failed))
        {
            Log.Info(whisperKey != key ? "Speech model settings changed: loading the model again" : "The last attempt to load the speech model failed: trying again");
            var old = whisperCache; whisperCache = null;
            _ = old.DisposeAsync();
        }
        if (whisperCache == null)
        {
            whisperKey = key;
            whisperCache = new HostedTranscriber(Helper, ModelsDir, settings.SpeechLanguage, WhisperModels.Get(modelId).Type, Report, AskRepair, device,
                cpuModel: cpuModel == null ? null : WhisperModels.Get(cpuModel).Type,
                onText: TextHeard,
                onRun: () => { if (loadTextAhead) llmCache?.Preload(); },
                makeRoom: async () =>
                {
                    if (cardFreed is { } freed) await freed;
                    if (SmallCard && llmCache is { UsesGpu: true } l) await l.UnloadAsync();
                },
                onGpuFailed: (_, hung) =>
                {
                    ui.Post(() => { lights.MarkGpuFailed(); UpdateLights(); });
                    // Only a hang is remembered across starts. A load error or full video memory (e.g. a game is running) is often
                    // temporary: the loaded CPU model stays for this session, and the next start tries the card again.
                    if (!hung) return;
                    // "Automatic" is kept after a first hang (this transcriber stays on the CPU, the next start tries the card
                    // again). A card that hangs twice in a row would make every start wait, so then the CPU is remembered.
                    if (autoDevice && settings.GpuHangs == 0)
                    {
                        ui.Post(() => { settings.GpuHangs = 1; try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } });
                        return;
                    }
                    currentWarn?.Invoke(Strings.Get("GpuFellBack"));
                    var next = settings.WhisperModel == "auto" ? WhisperModels.ForCpu(modelId) : modelId;
                    whisperKey = $"{next}|{WhisperDevice.Cpu}|{settings.SpeechLanguage}|";   // it runs on the CPU now: no reload because of the changed setting
                    // Called on the transcription thread: the settings are changed and saved on the UI thread, which saves them too
                    // (two writers of the same file would collide).
                    ui.Post(() => { settings.WhisperDevice = "cpu"; settings.GpuHangs = 0; try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } });
                });
        }
        s.Whisper = whisperCache;
        // Speech and title model do not fit into a small card together (turbo plus title model ran several times slower on 4 GB).
        // They can take turns on it, but loading the title model onto the card takes long (35 s on a GTX 970, each time):
        // - "Graphics card only": turns, because nothing may run on the CPU; a run first makes all transcripts, then all titles.
        // - "Automatic": the title model on the CPU next to the loaded speech model, unless so many notes wait that turns
        //   are faster by the times measured on this PC.
        var strict = settings.WhisperDevice == "gpu";
        var bothLocal = settings.UseLlm && !settings.Api.TextEnabled && !settings.Api.TranscribesAll;   // both steps really run here
        var turns = SmallCard && (device == WhisperDevice.Gpu || device == WhisperDevice.Auto && bothLocal && !onlineOnly && CardTimings.CardPays(settings, waiting));
        var llmOnGpu = device == WhisperDevice.Cpu || !SmallCard || turns;
        s.Collect = turns && bothLocal;
        if (turns) Log.Info($"Small graphics card: the speech model and the AI model take turns on it ({waiting} note(s) in this run)");
        if (llmCache != null && (!settings.UseLlm || llmCache.Failed || llmCache.UsesGpu != llmOnGpu || llmCache.GpuOnly != (strict && llmOnGpu)))
        {
            // The old one may hold the card: the speech model waits until it has let go (see makeRoom above).
            var old = llmCache; llmCache = null;
            cardFreed = Task.Run(async () => { try { await old.UnloadAsync(); } catch (Exception ex) { Log.Error("Releasing the AI model failed", ex); } finally { old.Dispose(); } });
        }
        if (settings.UseLlm) llmCache ??= new HostedLlm(Helper, ModelsDir, Report, AskRepair, llmOnGpu,
            makeRoom: async () => { if (SmallCard && whisperCache is { UsingGpu: true } w) await w.UnloadAsync(); },
            gpuOnly: strict,
            onNoCard: why => { Log.Info("No AI title: " + why); currentWarn?.Invoke(Strings.Get("TitleNoCard")); },
            onTimed: (onCard, withLoading, seconds) => ui.Post(() => { CardTimings.Note(settings, onCard, withLoading, seconds); timingsChanged = true; }));
        // The title model on the CPU is loaded while the card still transcribes. Not when an online service makes the titles
        // (the local model only stands in for it then), and not on the card, where the two would load at the same time.
        loadTextAhead = settings.UseLlm && !llmOnGpu && !settings.Api.TextEnabled;
        s.Llm = onlineOnly && !ProcessingActive ? null : llmCache;   // in the tray as "inactive" no model runs on this PC
        var api = settings.Api;
        Log.Info(localSpeech ? $"Transcription backend: local {modelId} on {device}"
            : api.SendsLongOnly ? $"Transcription backend: local {modelId} on {device}; recordings of 2 minutes or more online ({api.TranscribeProvider}, fallback mode {settings.FallbackMode})"
            : api.TranscribeEnabled ? $"Transcription backend: online ({api.TranscribeProvider}); local {modelId} on {device} is used only as fallback (mode {settings.FallbackMode})" : $"Transcription backend: local {modelId} on {device}");
        var policy = new FallbackPolicy(settings.FallbackMode switch
        {
            _ when finishLater => (_, _) => Task.FromResult(true),   // the simple title stands in, a better one follows later
            "always" when !onlineOnly => (_, error) => FallbackBySetting(true, error),
            "never" when !onlineOnly => (_, error) => FallbackBySetting(false, error),
            "never" => (_, _) => Task.FromResult(false),
            _ when onlineOnly => (_, _) => Task.FromResult(true),   // only titles and corrections are left to stand in for
            _ => AskFallback
        });

        // The transcriber that really ran (the cloud or the local fallback) is noted for the transcript it made.
        TranscriptSource? used = null;
        s.UsedBy = () => used;
        IReadOnlyList<TimedWord> words = [];   // an online service gives no times
        Exception? serviceError = null;   // why the local model stood in
        // The model and the device of the run itself, not of the settings: the helper may have gone over to the CPU.
        void UsedLocal(TranscriptSource x)
        {
            used = x with { Model = WhisperTranscriber.Slug(s.Whisper.ActiveModel), Provider = s.Whisper.UsingGpu ? "GPU" : "CPU" };
            words = s.Whisper.Words;
        }
        ITranscriber local = new TrackedTranscriber(s.Whisper, new(false, "", modelId), UsedLocal);
        ITranscriber transcriber = local;
        // Used in place of the cloud service: noted as such, so that it can be told from a local transcript by choice.
        var fallback = new TrackedTranscriber(s.Whisper, new(false, "", modelId, Fallback: true), UsedLocal);
        if (api.TranscribeEnabled && !localSpeech)
        {
            try
            {
                var ep = api.ToEndpoint(api.TranscribeProvider, true);
                var cloud = new TrackedTranscriber(ApiTranscriber.Create(ep, settings.SpeechLanguage, report: Report),
                    new(true, Jotter.Core.ApiProviders.Get(api.TranscribeProvider).Name, ep.Model.Length > 0 ? ep.Model : "default"), x => { used = x; words = []; redo.ServiceWorks(); });
                transcriber = onlineOnly ? cloud : new FallbackTranscriber(cloud, fallback, w => { CloudFailed(false); Warn(w); }, policy, ex => serviceError = ex);
            }
            catch (Exception ex) when (!onlineOnly) { transcriber = fallback; Log.Error("API transcription is not usable", ex); CloudFailed(false); Warn("API transcription is not usable (" + ex.Message + "). Using local Whisper."); }
            if (api.SendsLongOnly && !onlineOnly) transcriber = new ByLengthTranscriber(transcriber, local, online => ui.Post(() => { longOnline = online; UpdateLights(); }));
        }

        // What wrote the title that was made last; null for the plain title, which no model wrote.
        TranscriptSource? titledBy = null;
        ITitleGenerator localTitles = new TrackedTitles(s.Llm != null ? s.Llm : new HeuristicTitleGenerator(),
            () => s.Llm is { TitleByModel: true } l ? new(false, l.OnGpu ? "GPU" : "CPU", LocalLlm.ModelName, Fallback: api.TextEnabled) : null, by => titledBy = by);
        ITitleGenerator titles = localTitles;
        ITranscriptCorrector? corrector = s.Llm;
        var aiTitles = settings.UseLlm || api.TextEnabled;
        var simpleTitle = !api.TextEnabled;   // only looked at with finishLater
        if (api.TextEnabled)
        {
            var ep = api.ToEndpoint(api.TextProvider, false);
            var tasks = new TextTasks(new ApiTextClient(ep).AskAsync, new HeuristicTitleGenerator());
            var cloudTitles = new TrackedTitles(tasks, () => tasks.TitleByModel
                ? new(true, Jotter.Core.ApiProviders.Get(api.TextProvider).Name, ep.Model.Length > 0 ? ep.Model : "default") : null, by => titledBy = by);
            var fb = new FallbackText(cloudTitles, tasks, localTitles, s.Llm, w => { simpleTitle = true; CloudFailed(true); Warn(w); }, policy);
            titles = fb; corrector = fb;
        }
        var edits = settings.NormalizeAudio || settings.TrimSilence || settings.DeclickAudio || settings.DenoiseAudio;
        s.Proc = new NoteProcessor(platform.CreateAudioTools(settings.DeclickAudio && !finishLater, settings.DenoiseAudio && !finishLater), transcriber, titles, corrector, Report, OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, settings.Folder))
            {
                Normalize = settings.NormalizeAudio && !finishLater, Trim = settings.TrimSilence && !finishLater, Stars = stars,
                // A transcript that waits for its title (collected run) keeps its own source: "used" is the one of the recording heard last.
                HeardWith = () => used?.Encode(),
                WordsHeard = () => words, WordTimes = wordTimes,
                FinishingWith = source => { if (TranscriptSource.Decode(source) is { } by) used = by; },
                TranscriptWritten = (txt, titled) =>
                {
                    if (finishLater && titled && NoteFiles.FindAudio(Path.GetDirectoryName(txt)!, Path.GetFileNameWithoutExtension(txt)) is { } made)
                    {
                        later.Add(made, edits, aiTitles && simpleTitle);
                        simpleTitle = !api.TextEnabled;
                    }
                    if (used is not { } by || SourceKey(txt) is not { } key) return;
                    sources.Set(key, by, dirty: true, asMade: true);
                    if (by.Fallback && serviceError != null && CloudFailures.Of(serviceError).Passes()) redo.Add(txt, key, titled);
                },
                TitleWritten = name => { if (titledBy is { } by) titleSources.Set(TranscriptSource.TitleKey(name), by, dirty: true); },
            };
        return s;
    }
}
