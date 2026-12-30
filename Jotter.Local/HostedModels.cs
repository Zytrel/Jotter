
using Jotter.Core;

namespace Jotter.Local;

/// <summary>A running helper process, seen from Jotter.</summary>
public interface IHostLink : IDisposable
{
    Stream ToHost { get; }
    Stream FromHost { get; }
    /// <summary>Ends the process. Disposing does the same.</summary>
    void Kill();
}

/// <param name="cpuOnly">The helper must not touch the graphics card.</param>
public delegate IHostLink HostLauncher(bool cpuOnly);

/// <summary>The helper process ended without an answer.</summary>
public sealed class HostDiedException() : InvalidOperationException("The model helper process ended unexpectedly.");

/// <summary>One helper process and the talk with it: started on first use, gone after a crash, a hang or <see cref="Dispose"/>.</summary>
sealed class HostConnection(HostLauncher launch, bool cpuOnly = false) : IDisposable
{
    // Shorter than the helper's own wait for its native code (Watchdog: 15 s): a helper that answers in time has really
    // stopped, and one whose native code runs on is never kept.
    static readonly TimeSpan CancelLimit = TimeSpan.FromSeconds(12);
    readonly SemaphoreSlim gate = new(1, 1);
    IHostLink? link;

    /// <summary>Whether the next helper that is started must leave the graphics card alone.</summary>
    public bool CpuOnly { get; set; } = cpuOnly;

    public async Task<HostMessage> RequestAsync(HostMessage request, byte[]? data, TimeSpan silence, Action<HostMessage> onEvent,
        ModelRepairPrompt? askRepair, ModelDownload download, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        // False until the helper has answered this request to its end. Whatever else ends the talk (no answer, a broken
        // frame, a failed question to the user) leaves a helper that still works on it: it must not get the next request.
        var settled = false;
        try
        {
            var fresh = link == null;
            var host = link ??= launch(CpuOnly);
            try { Send(host, request, data); }
            catch (HostDiedException) when (!fresh)
            {
                // It was gone before this request: not this recording's doing.
                host = link = launch(CpuOnly);
                Send(host, request, data);
            }
            var cancel = new TaskCompletionSource();
            using var registration = ct.Register(() => cancel.TrySetResult());
            var cancelSent = false;
            while (true)
            {
                var read = Task.Run(() => HostFrames.Read(host.FromHost));
                var limit = cancelSent ? CancelLimit : silence;
                using var timer = new CancellationTokenSource();
                var waits = new List<Task> { read, Task.Delay(limit, timer.Token) };
                if (!cancelSent) waits.Add(cancel.Task);
                var first = await Task.WhenAny(waits);
                timer.Cancel();
                if (first == cancel.Task)
                {
                    // Give it the chance to stop by itself and keep the loaded model; the pending read is taken up again.
                    cancelSent = true;
                    try { Send(host, new() { Op = "cancel" }); } catch (HostDiedException) { }
                    first = await Task.WhenAny(read, Task.Delay(CancelLimit));
                }
                if (first != read)
                {
                    Drop();
                    ct.ThrowIfCancellationRequested();
                    throw new TimeoutException($"No answer from the model helper for {limit.TotalSeconds:0} seconds.");
                }
                if (await read is not var (message, _))
                {
                    Drop();
                    ct.ThrowIfCancellationRequested();
                    throw new HostDiedException();
                }
                switch (message.Op)
                {
                    case "log": if (message.Kind == "ERROR") Log.Error("Helper: " + message.Text); else Log.Info("Helper: " + message.Text); break;
                    case "repair":
                        var yes = !ct.IsCancellationRequested && askRepair != null && await askRepair(message.Path!, message.Text!);
                        Send(host, new() { Op = "answer", Flag = yes });
                        break;
                    case "download":
                        try
                        {
                            await download(message.Text!, message.Path!, Enum.Parse<ProgressKind>(message.Kind!), ct);
                            Send(host, new() { Op = "answer", Flag = true });
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            Send(host, new() { Op = "cancel" });   // first, so that the helper does not take this for a failed download
                            Send(host, new() { Op = "answer" });
                        }
                        catch (Exception ex)
                        {
                            Log.Error("Downloading " + message.Text + " failed", ex);
                            Send(host, new() { Op = "answer", Text = ex.Message });
                        }
                        break;
                    case "result":
                        settled = true;
                        ct.ThrowIfCancellationRequested();
                        return message;
                    case "error":
                        // After a run that did not finish in time, native code may still be busy in the helper: a new one next time.
                        settled = message.Kind != "timeout";
                        ct.ThrowIfCancellationRequested();
                        if (message.Kind == "cancelled") throw new OperationCanceledException();
                        throw message.Kind == "load" ? new ModelLoadException(message.Text!, new InvalidOperationException(message.Text)) : new InvalidOperationException(message.Text);
                    default: onEvent(message); break;
                }
            }
        }
        finally
        {
            if (!settled) Drop();
            gate.Release();
        }
    }

    void Send(IHostLink host, HostMessage message, byte[]? data = null)
    {
        try { HostFrames.Write(host.ToHost, message, data); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { Drop(); throw new HostDiedException(); }
    }

    /// <summary>A helper process is there (with whatever it has loaded).</summary>
    public bool Alive => link != null;

    /// <summary>Ends the process; the next request starts a new one.</summary>
    public void Drop() => Interlocked.Exchange(ref link, null)?.Dispose();

    /// <summary>
    /// Ends the process once it has no request to work on, and comes back when it is gone and the video memory it held is
    /// free again (the driver can take a moment for that). A running request is waited for, never cut off.
    /// </summary>
    /// <param name="heldCard">The model was on the card: only then is there video memory to wait for.</param>
    public async Task ReleaseAsync(bool heldCard)
    {
        await gate.WaitAsync();
        try
        {
            if (link == null) return;
            var before = heldCard ? VideoMemory.UsedMb() : null;
            Drop();
            for (var i = 0; before != null && i < 12 && VideoMemory.UsedMb() > before - 500; i++) await Task.Delay(250);
        }
        finally { gate.Release(); }
    }

    public void Dispose() => Drop();
}

/// <summary>Local Whisper in a helper process. When that dies on the graphics card, the recording is finished on the CPU.</summary>
public sealed class HostedTranscriber(HostLauncher launch, string modelDir, string language, SpeechModel type, Action<ProgressInfo>? report = null,
    ModelRepairPrompt? askRepair = null, WhisperDevice device = WhisperDevice.Auto, Action<string, bool>? onGpuFailed = null, SpeechModel? cpuModel = null,
    ModelDownload? download = null, Action? onRun = null, Func<Task>? makeRoom = null, Action<string, bool>? onText = null)
    : ITranscriber, IAsyncDisposable
{
    // "CPU only" (chosen, or because the card is old or small): the helper never loads the graphics card runtime at all.
    readonly HostConnection host = new(launch, cpuOnly: device == WhisperDevice.Cpu);
    ModelLoadException? setupFailure;
    bool dropAfterRun;
    bool cardHung;    // the card did not answer in time: this transcriber stays on the CPU (a new one tries the card again)
    volatile bool disposed;

    // "Loaded" ends with the helper: an unload that came in while a run was finishing must not be undone by that run's result.
    bool loadedFlag, usingGpuFlag;
    public bool Loaded { get => loadedFlag && host.Alive; private set => loadedFlag = value; }
    public bool UsingGpu { get => usingGpuFlag && host.Alive; private set => usingGpuFlag = value; }
    public SpeechModel ActiveModel { get; private set; } = device == WhisperDevice.Cpu ? cpuModel ?? type : type;
    public bool Failed => setupFailure != null;
    /// <summary>The words of the last transcript with their times.</summary>
    public IReadOnlyList<TimedWord> Words { get; private set; } = [];

    Task Download(string url, string path, ProgressKind kind, CancellationToken ct) =>
        download?.Invoke(url, path, kind, ct) ?? ModelDownloader.EnsureAsync(url, path, kind, report, ct);

    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (setupFailure != null) throw setupFailure;
        byte[] bytes;
        if (wav is MemoryStream whole && whole.Position == 0) bytes = whole.ToArray();
        else
        {
            using var buffer = new MemoryStream();
            await wav.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        // The helper has its own, tighter limits; this one is for a helper that says nothing at all any more. It has to be
        // longer than the longest stretch the helper is silent for: one run on the CPU.
        var silence = WhisperTranscriber.Limit(gpu: false, WhisperTranscriber.Seconds(bytes.Length), type) + TimeSpan.FromMinutes(5);
        // After a hang the card is left alone: the helper was ended with it, and a new one would only hang again.
        var now = cardHung ? WhisperDevice.Cpu : device;
        if (!host.Alive) Loaded = UsingGpu = false;   // a new helper starts with nothing loaded
        // On a card too small for both models, the text model leaves it first.
        if (makeRoom != null && now != WhisperDevice.Cpu && !Loaded) await makeRoom();
        onRun?.Invoke();   // e.g. the text model starts loading on the CPU while this one works
        var request = new HostMessage
        {
            Op = "transcribe", ModelDir = modelDir, Language = language, Model = type.ToString(), CpuModel = cpuModel?.ToString(), Device = now
        };
        try
        {
            try { return Done(await host.RequestAsync(request, bytes, silence, OnEvent, askRepair, Download, ct)); }
            // Not when Jotter itself ended the helper (closing in the middle of a run): nothing is started then.
            catch (Exception ex) when (ex is HostDiedException or TimeoutException && now != WhisperDevice.Cpu && !disposed)
            {
                Loaded = UsingGpu = false;
                // Not reported as "hung": that would be remembered in the settings, and this is about one recording only.
                Log.Error("The speech model helper failed", ex);
                if (now == WhisperDevice.Gpu)
                    throw new InvalidOperationException("The graphics card failed (driver problem or not enough video memory). The recording is kept.", ex);
                onGpuFailed?.Invoke("The graphics card failed (driver problem or not enough video memory). This recording is transcribed on the CPU.", false);
                using var cpu = new HostConnection(launch, cpuOnly: true);
                var result = await cpu.RequestAsync(request with { Device = WhisperDevice.Cpu }, bytes, silence, OnEvent, askRepair, Download, ct);
                ActiveModel = Enum.Parse<SpeechModel>(result.Model!); Words = result.Words ?? [];
                return result.Text ?? "";
            }
        }
        catch (ModelLoadException ex) { setupFailure = ex; throw; }
        finally
        {
            // A hung context stays in the helper: ending the process is the only clean way to free its memory.
            if (dropAfterRun) { dropAfterRun = false; host.CpuOnly = true; host.Drop(); Loaded = UsingGpu = false; }
        }
    }

    string Done(HostMessage result)
    {
        Loaded = true; UsingGpu = result.UsingGpu; ActiveModel = Enum.Parse<SpeechModel>(result.Model!); Words = result.Words ?? [];
        return result.Text ?? "";
    }

    void OnEvent(HostMessage m)
    {
        if (m.Op == "gpufailed") { if (m.Flag) dropAfterRun = cardHung = true; onGpuFailed?.Invoke(m.Text!, m.Flag); }
        else if (m.Op == "progress") report?.Invoke(new ProgressInfo(Enum.Parse<ProgressKind>(m.Kind!), m.Number));
        else if (m.Op == "text") onText?.Invoke(m.Text ?? "", m.Flag);
    }

    /// <summary>Takes the model out of memory; the next recording loads it again. Waits for a run that is going on.</summary>
    public async Task UnloadAsync()
    {
        if (!Loaded) return;
        await host.ReleaseAsync(UsingGpu);
        Loaded = UsingGpu = false;
    }

    public ValueTask DisposeAsync() { disposed = true; host.Dispose(); Loaded = UsingGpu = false; return ValueTask.CompletedTask; }
}

/// <summary>The local text model in a helper process. When it dies, one more try without the card, then the simple title.</summary>
public sealed class HostedLlm : IAsyncTitleGenerator, ITranscriptCorrector, IDisposable
{
    // Downloading and loading report progress or finish well within this.
    static readonly TimeSpan Silence = TimeSpan.FromMinutes(15);

    readonly HostLauncher launch;
    readonly HostConnection host;
    readonly string modelDir;
    readonly Action<ProgressInfo>? report;
    readonly ModelRepairPrompt? askRepair;
    readonly HeuristicTitleGenerator fallback = new();
    readonly TextTasks tasks;
    readonly Func<Task>? makeRoom;
    readonly Action<string>? onNoCard;
    readonly Action<bool, bool, double>? onTimed;
    volatile bool loadedFlag;
    bool loaded { get => loadedFlag && host.Alive; set => loadedFlag = value; }   // ends with the helper, whatever a finishing request says

    /// <summary>"Graphics card only": the model never runs on the CPU. Without the card there is the simple title, and no correction.</summary>
    public bool GpuOnly { get; }

    public bool Failed { get; private set; }
    public bool UsesGpu { get; }
    /// <summary>
    /// Where the model works, for the status lights: what was asked for until the helper has answered once, then what it reports
    /// (the CPU when the card was too full, or after the helper died on the card).
    /// </summary>
    public bool OnGpu => onGpu;
    volatile bool onGpu;
    volatile bool disposed;

    /// <param name="makeRoom">Runs before the model is loaded onto the card: there the speech model can be asked to leave it.</param>
    /// <param name="onTimed">After each answer: on the card, with loading the model, seconds.</param>
    /// <param name="onNoCard">With <paramref name="gpuOnly"/>: told (in English, for the log and a warning) why the card could not be used.</param>
    public HostedLlm(HostLauncher launch, string modelDir, Action<ProgressInfo>? report = null, ModelRepairPrompt? askRepair = null, bool useGpu = true,
        Func<Task>? makeRoom = null, bool gpuOnly = false, Action<string>? onNoCard = null, Action<bool, bool, double>? onTimed = null)
    {
        this.onTimed = onTimed;
        this.makeRoom = makeRoom;
        this.onNoCard = onNoCard;
        GpuOnly = gpuOnly && useGpu;
        this.launch = launch;
        this.modelDir = modelDir;
        this.report = report;
        this.askRepair = askRepair;
        UsesGpu = onGpu = useGpu;
        host = new(launch, cpuOnly: !useGpu);   // on the CPU the graphics card runtime and driver are not loaded at all
        tasks = new(AskAsync, fallback, wordByWord: true);
    }

    async Task<string?> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        if (Failed || disposed) return null;
        var request = new HostMessage { Op = "ask", ModelDir = modelDir, System = system, Text = user, Number = maxTokens, Flag = UsesGpu, Device = Device };
        void OnEvent(HostMessage m) { if (m.Op == "progress") report?.Invoke(new ProgressInfo(Enum.Parse<ProgressKind>(m.Kind!), m.Number)); }
        try
        {
            if (!host.Alive) loaded = false;   // a new helper starts with nothing loaded
            var withLoading = !loaded;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (makeRoom != null && UsesGpu && !loaded) await makeRoom();
            HostMessage result;
            var stays = true;   // the helper that answered is kept, with the model in it
            try { result = await host.RequestAsync(request, null, Silence, OnEvent, askRepair, Download, ct); }
            catch (Exception ex) when (ex is HostDiedException or TimeoutException && !disposed)   // not when Jotter itself ended it
            {
                stays = false;
                if (GpuOnly)
                {
                    Log.Error("The AI model helper failed on the graphics card; \"Graphics card only\" is selected, so the CPU is not used instead", ex);
                    onNoCard?.Invoke("the graphics card failed");
                    loaded = false;
                    return null;
                }
                Log.Error("The AI model helper failed, trying once without the graphics card", ex);
                onGpu = false;   // the light follows the second try while it runs
                using var cpu = new HostConnection(launch, cpuOnly: true);
                result = await cpu.RequestAsync(request with { Flag = false }, null, Silence, OnEvent, askRepair, Download, ct);
            }
            Failed = result.Flag;
            onGpu = result.UsingGpu;
            loaded = stays && result.Kind != NoRoom;
            if (result.Kind == NoRoom) onNoCard?.Invoke("the graphics card does not have enough free memory");
            else if (stays && result.Text != null) onTimed?.Invoke(result.UsingGpu, withLoading, clock.Elapsed.TotalSeconds);
            return result.Text;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Error("Local AI request failed", ex); return null; }
    }

    Task Download(string url, string path, ProgressKind kind, CancellationToken ct) => ModelDownloader.EnsureAsync(url, path, kind, report, ct);

    public string Generate(string transcript) => tasks.Generate(transcript);
    public Task<string> GenerateAsync(string transcript, CancellationToken ct = default) => tasks.GenerateAsync(transcript, ct);
    /// <summary>The title of the model itself; null when it cannot be used (no simple title instead).</summary>
    public Task<string?> TitleOrNullAsync(string transcript, CancellationToken ct = default) => tasks.TitleOrNullAsync(transcript, ct);
    public Task<string> CorrectAsync(string transcript, CancellationToken ct = default) => tasks.CorrectAsync(transcript, ct);

    /// <summary>In a "result": the model was not loaded, because it may only use the card and the card is full right now.</summary>
    public const string NoRoom = "noroom";

    WhisperDevice Device => GpuOnly ? WhisperDevice.Gpu : WhisperDevice.Auto;

    /// <summary>Takes the model out of memory; the next title loads it again. Waits for a request that is going on.</summary>
    public async Task UnloadAsync()
    {
        if (!loaded) return;
        await host.ReleaseAsync(onGpu);
        loaded = false;
    }

    int warming;

    /// <summary>
    /// Loads the model in the background, so that it is ready when the transcript is: called while the speech model works.
    /// Nothing is shown for it, and nothing is downloaded: a missing file is fetched when the first title is asked for.
    /// </summary>
    public void Preload()
    {
        if (loaded || Failed || disposed || !File.Exists(Path.Combine(modelDir, LocalLlm.ModelFile))) return;
        if (Interlocked.Exchange(ref warming, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var request = new HostMessage { Op = "warm", ModelDir = modelDir, Flag = UsesGpu, Device = Device, System = TextTasks.LocalTitlePrompt };   // a title comes next
                var result = await host.RequestAsync(request, null, Silence, _ => { }, askRepair, Download, CancellationToken.None);
                Failed = result.Flag;
                onGpu = result.UsingGpu;
                loaded = result.Kind != NoRoom;
            }
            // The first title starts a new helper and loads the model itself, with everything that can go wrong handled there.
            catch (Exception ex) { if (!disposed) Log.Error("Loading the AI model ahead failed", ex); }
            finally { warming = 0; }
        });
    }

    public void Dispose() { disposed = true; host.Dispose(); }
}
