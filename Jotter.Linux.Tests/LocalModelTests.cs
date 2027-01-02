using Jotter.Core;
using Jotter.Local;

namespace Jotter.Linux.Tests;

/// <summary>The helper for the local models and its native files, without a real model (those have hundreds of megabytes).</summary>
public sealed class LocalModelTests : InFolder
{
    static IHostLink Launch(bool cpuOnly) => new HostProcess(Path.Combine(AppContext.BaseDirectory, HostProcess.Program), cpuOnly);

    /// <summary>A damaged model is refused by the native code: the files for it were found and loaded.</summary>
    [Theory, InlineData(SpeechModel.Tiny), InlineData(SpeechModel.ParakeetV3)]
    public async Task A_damaged_speech_model_is_an_error_and_not_the_end_of_the_helper(SpeechModel model)
    {
        var path = Path.Combine(Dir, WhisperTranscriber.FileName(model));
        using (var f = File.Create(path)) f.SetLength(WhisperTranscriber.MinBytes(model) + 1_000_000);   // takes no room on the disk
        await using var t = new HostedTranscriber(Launch, Dir, "de", model, device: WhisperDevice.Cpu, download: (_, _, _, _) => Task.CompletedTask);
        var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => t.TranscribeAsync(new MemoryStream(new byte[64_000])));
        Assert.Contains("Failed to load the whisper model", ex.Message);   // what Whisper.net says of a file it has read
    }

    [Fact] public void The_files_of_the_text_model_can_be_loaded()
    {
        Assert.NotNull(LlamaCpuBackend.Preload());
        LLama.Native.NativeApi.llama_empty_call();
    }
}
