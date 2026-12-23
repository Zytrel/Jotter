using System.Collections.Concurrent;
using Whisper.net.Ggml;
using Whisper.net.LibraryLoader;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>What a helper process does with one request. It is created for the first request and serves all later ones.</summary>
public interface IModelEngine : IDisposable
{
    Task<HostMessage> RunAsync(HostMessage request, byte[] data, HostCallbacks calls, CancellationToken ct);
}

/// <summary>What an engine can tell or ask Jotter while it works.</summary>
public sealed record HostCallbacks(Action<ProgressInfo> Report, ModelRepairPrompt AskRepair, Action<string, bool> GpuFailed);

/// <summary>
/// The helper process side: the local models run here, because running out of video memory can end the process inside the
/// driver, which no exception handling catches. Jotter notices that and goes on.
/// </summary>
public static class ModelHost
{
    /// <summary>Serves requests until Jotter closes the pipe.</summary>
    public static void Serve(Stream input, Stream output, Func<HostMessage, IModelEngine> create, bool forwardLog = false)
    {
        IModelEngine? engine = null;
        CancellationTokenSource? running = null;
        TaskCompletionSource<bool>? question = null;
        var usingGpu = false; string? model = null;
        void Send(HostMessage m) { try { HostFrames.Write(output, m); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { } }

        // Only in a real helper process: the log is process-wide, and Jotter would forward its own lines to itself.
        if (forwardLog) Log.Forward = (level, text) => Send(new() { Op = "log", Kind = level, Text = text });
        var calls = new HostCallbacks(
            p => Send(new() { Op = "progress", Kind = p.Kind.ToString(), Number = p.Percent, UsingGpu = usingGpu, Model = model }),
            (path, reason) =>
            {
                question = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Send(new() { Op = "repair", Path = path, Text = reason });
                return question.Task;
            },
            (text, hung) => Send(new() { Op = "gpufailed", Text = text, Flag = hung }));

        while (HostFrames.Read(input) is var (message, data))
        {
            if (message.Op == "cancel") { running?.Cancel(); question?.TrySetResult(false); }
            else if (message.Op == "answer") question?.TrySetResult(message.Flag);
            else
            {
                var cts = running = new CancellationTokenSource();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        engine ??= create(message);
                        var result = await engine.RunAsync(message, data, calls, cts.Token);
                        (usingGpu, model) = (result.UsingGpu, result.Model);
                        Send(result);
                    }
                    catch (OperationCanceledException) { Send(new() { Op = "error", Kind = "cancelled" }); }
                    catch (Exception ex)
                    {
                        Log.Error("The model helper failed", ex);
                        Send(new() { Op = "error", Kind = ex is ModelLoadException ? "load" : "other", Text = ex.Message });
                    }
                });
            }
        }
        if (forwardLog) Log.Forward = null;
        running?.Cancel();
    }

    /// <param name="cpuOnly">After a crash: the helper must not touch the card again.</param>
    public static IModelEngine CreateEngine(HostMessage first, IGpuBackend gpu, bool cpuOnly)
    {
        if (cpuOnly) RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx];
        return first.Op == "transcribe" ? new WhisperEngine(gpu) : new LlmEngine(gpu);
    }

    sealed class WhisperEngine(IGpuBackend gpu) : IModelEngine
    {
        WhisperTranscriber? transcriber;
        HostCallbacks calls = null!;

        public async Task<HostMessage> RunAsync(HostMessage r, byte[] data, HostCallbacks now, CancellationToken ct)
        {
            calls = now;
            transcriber ??= new WhisperTranscriber(r.ModelDir!, r.Language!, Enum.Parse<GgmlType>(r.Model!), p => calls.Report(p), (p, why) => calls.AskRepair(p, why), r.Device,
                (text, hung) => calls.GpuFailed(text, hung), gpu, r.CpuModel == null ? null : Enum.Parse<GgmlType>(r.CpuModel));
            var text = await transcriber.TranscribeAsync(new MemoryStream(data), ct);
            return new() { Op = "result", Text = text, UsingGpu = transcriber.UsingGpu, Model = transcriber.ActiveModel.ToString() };
        }

        public void Dispose() => transcriber?.DisposeAsync().AsTask().Wait();
    }

    sealed class LlmEngine(IGpuBackend gpu) : IModelEngine
    {
        LocalLlm? llm;
        HostCallbacks calls = null!;

        public async Task<HostMessage> RunAsync(HostMessage r, byte[] data, HostCallbacks now, CancellationToken ct)
        {
            calls = now;
            llm ??= new LocalLlm(r.ModelDir!, p => calls.Report(p), (p, why) => calls.AskRepair(p, why), gpu, r.Flag);
            var answer = await llm.AskAsync(r.System!, r.Text!, r.Number, ct);
            return new() { Op = "result", Text = answer, Flag = llm.Failed };
        }

        public void Dispose() => llm?.Dispose();
    }
}
