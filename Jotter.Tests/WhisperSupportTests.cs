using System.Net;
using System.Net.Http.Headers;
using Jotter.Core;
using Jotter.Local;

namespace Jotter.Tests;

public class WhisperSupportTests
{
    [Theory]
    [InlineData(null, null, "small")]
    [InlineData("NVIDIA GeForce GTX 1050", 2048L, "base")]
    [InlineData("NVIDIA GeForce GTX 1650", 4096L, "small")]
    [InlineData("NVIDIA GeForce GTX 960", 4096L, "small")]
    [InlineData("NVIDIA GeForce GTX 970", 4096L, "large-v3-turbo")]
    [InlineData("NVIDIA GeForce RTX 2060", 6144L, "medium")]
    [InlineData("NVIDIA GeForce RTX 3060", 12288L, "large-v3-turbo")]
    [InlineData("AMD Radeon RX 7800 XT", 16384L, "small")]
    public void Recommends_model_by_card(string? name, long? mb, string expected) => Assert.Equal(expected, WhisperModels.Recommend(name, mb));

    [Theory]
    [InlineData("large-v3-turbo", "small")]
    [InlineData("large-v3", "small")]
    [InlineData("medium", "small")]
    [InlineData("small", "small")]
    [InlineData("base", "base")]
    public void Cpu_never_gets_more_than_small(string model, string expected) => Assert.Equal(expected, WhisperModels.ForCpu(model));

    [Fact]
    public async Task Watchdog_returns_result()
        => Assert.Equal(7, await Watchdog.RunAsync(_ => Task.FromResult(7), TimeSpan.FromSeconds(5), CancellationToken.None));

    [Fact]
    public async Task Watchdog_times_out_on_hang()
        => await Assert.ThrowsAsync<TimeoutException>(() => Watchdog.RunAsync<int>(async ct => { await Task.Delay(Timeout.Infinite); return 1; }, TimeSpan.FromMilliseconds(100), CancellationToken.None));

    [Fact]
    public async Task Watchdog_honours_cancellation()
    {
        using var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Watchdog.RunAsync<int>(async ct => { await Task.Delay(Timeout.Infinite, ct); return 1; }, TimeSpan.FromSeconds(30), cts.Token));
    }

    sealed class Head(long len, string etag) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            resp.Content.Headers.ContentLength = len;
            resp.Headers.ETag = new EntityTagHeaderValue(etag);
            return Task.FromResult(resp);
        }
    }

    [Fact]
    public async Task Update_detected_by_size_and_etag_but_not_when_same()
    {
        var path = Path.Combine(Path.GetTempPath(), "jotter-model-" + Guid.NewGuid() + ".bin");
        File.WriteAllBytes(path, new byte[100]);
        try
        {
            Assert.Null(await ModelUpdates.CheckAsync("m", "http://x/m", path, default, new Head(100, "\"a\"")));      // baseline stored
            Assert.Null(await ModelUpdates.CheckAsync("m", "http://x/m", path, default, new Head(100, "\"a\"")));
            Assert.NotNull(await ModelUpdates.CheckAsync("m", "http://x/m", path, default, new Head(100, "\"b\"")));   // etag changed
            Assert.NotNull(await ModelUpdates.CheckAsync("m", "http://x/m", path, default, new Head(200, "\"a\"")));   // size changed
        }
        finally { File.Delete(path); File.Delete(path + ".etag"); }
    }

    [Theory]
    [InlineData(true, false, false, true, true, true)]
    [InlineData(true, true, false, true, false, true)]
    [InlineData(true, false, true, true, true, false)]
    [InlineData(true, true, true, true, false, false)]
    [InlineData(true, false, false, false, true, false)]
    [InlineData(false, false, false, true, false, false)]
    public void Update_check_skips_models_replaced_by_api(bool check, bool apiT, bool apiX, bool llm, bool w, bool l)
        => Assert.Equal((w, l), ModelUpdates.Wanted(check, apiT, apiX, llm));

    [Theory]
    [InlineData("NVIDIA GeForce GTX 970", 4096L, false)]
    [InlineData("NVIDIA GeForce GTX 980", 4096L, false)]
    [InlineData("NVIDIA GeForce GTX 960", 4096L, true)]
    [InlineData("NVIDIA GeForce GTX 980 Ti", 6144L, false)]
    [InlineData("NVIDIA GeForce GTX 1060", 3072L, true)]
    [InlineData("NVIDIA GeForce GTX 1080", 8192L, false)]
    [InlineData("NVIDIA GeForce RTX 3060", 12288L, false)]
    [InlineData("NVIDIA GeForce GTX 750 Ti", 8192L, true)]
    [InlineData("Intel(R) UHD Graphics 630", 8192L, true)]
    [InlineData("AMD Radeon(TM) Graphics", 8192L, true)]
    [InlineData("AMD Radeon RX 7800 XT", 16384L, false)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", 16384L, false)]
    [InlineData(null, null, false)]
    public void Old_or_small_cards_prefer_cpu(string? name, long? mb, bool expected) => Assert.Equal(expected, WhisperModels.PreferCpu(name, mb));
}

public class ModelErrorTests
{
    [Fact] public void Native_runtime_failures_are_not_blamed_on_the_model_file()
    {
        Assert.True(Jotter.Core.ModelErrors.IsNativeLibraryFailure(new TypeInitializationException("LLama.Native.NativeApi", new Exception("The native library cannot be correctly loaded."))));
        Assert.True(Jotter.Core.ModelErrors.IsNativeLibraryFailure(new InvalidOperationException("outer", new DllNotFoundException("cublas64_12.dll"))));
        Assert.True(Jotter.Core.ModelErrors.IsNativeLibraryFailure(new Exception("Failed to load native whisper library. Error: x")));
    }

    [Fact] public void Model_file_failures_still_offer_a_repair()
    {
        Assert.False(Jotter.Core.ModelErrors.IsNativeLibraryFailure(new Exception("Failed to load the whisper model.")));
        Assert.False(Jotter.Core.ModelErrors.IsNativeLibraryFailure(new IOException("The file is incomplete.")));
    }
}

public class ModelLoadFailureTests
{
    [Fact]
    public async Task Failed_model_setup_is_reported_once_and_not_retried_for_every_recording()
    {
        var dir = Path.Combine(Path.GetTempPath(), "jotter-model-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        // An incomplete model file and no repair prompt: setup fails at once, without any download.
        File.WriteAllBytes(Path.Combine(dir, "ggml-Small.bin"), new byte[1000]);
        try
        {
            await using var t = new WhisperTranscriber(dir, "en", SpeechModel.Small);
            var first = await Assert.ThrowsAsync<ModelLoadException>(() => t.TranscribeAsync(new MemoryStream()));
            Assert.True(t.Failed);
            File.Delete(Path.Combine(dir, "ggml-Small.bin"));   // a second attempt would now try to download: it must not
            var second = await Assert.ThrowsAsync<ModelLoadException>(() => t.TranscribeAsync(new MemoryStream()));
            Assert.Same(first, second);
            Assert.False(File.Exists(Path.Combine(dir, "ggml-Small.bin")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Phase_log_skips_repeated_lines_and_logs_downloads_every_ten_percent()
    {
        var f = new PhaseLogFilter();
        Assert.True(f.ShouldLog(new(ProgressKind.Transcribing), "Transcribing 1/7: a.m4a"));
        Assert.False(f.ShouldLog(new(ProgressKind.Transcribing), "Transcribing 1/7: a.m4a"));
        Assert.True(f.ShouldLog(new(ProgressKind.Transcribing), "Transcribing 2/7: b.m4a"));
        Assert.True(f.ShouldLog(new(ProgressKind.DownloadingWhisper, 0), "Downloading 0%"));
        Assert.False(f.ShouldLog(new(ProgressKind.DownloadingWhisper, 5), "Downloading 5%"));
        Assert.True(f.ShouldLog(new(ProgressKind.DownloadingWhisper, 10), "Downloading 10%"));
        Assert.False(f.ShouldLog(new(ProgressKind.DownloadingWhisper, 19), "Downloading 19%"));
        Assert.True(f.ShouldLog(new(ProgressKind.DownloadingWhisper, 20), "Downloading 20%"));
    }
}
