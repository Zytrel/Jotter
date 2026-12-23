using Jotter.Core;
using Jotter.Local;
using Xunit;

namespace Jotter.Tests;

/// <summary>The card returns nothing: without a finished check on the CPU, nothing is deleted or remembered as silent.</summary>
public class CardSilenceTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-silence").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    sealed class Audio : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) => new MemoryStream();
        public void NormalizeInPlace(string path) { }
    }

    sealed class SilentCard(Func<Task<string>> onCpu) : ITranscriber
    {
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => CardSilence.ConfirmAsync("", onCpu, () => { });
    }

    async Task<(bool Kept, bool Remembered)> RunAsync(string name, Func<Task<string>> onCpu)
    {
        var file = Path.Combine(dir, name);
        File.WriteAllText(file, "x");
        var noSpeech = new NoSpeechMemory();
        var processor = new NoteProcessor(new Audio(), new SilentCard(onCpu), new HeuristicTitleGenerator());
        try { await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), processor, noSpeech, new NoSpeechMemory(), () => false, default); }
        catch (OperationCanceledException) { }
        return (File.Exists(file), noSpeech.Contains(file));
    }

    // A new recording would be deleted, a named one remembered as silent.
    [Theory]
    [InlineData("Neue Aufnahme.m4a")]
    [InlineData("2026-12-03 0505 - Alt.m4a")]
    public async Task A_failed_check_keeps_the_recording(string name)
        => Assert.Equal((true, false), await RunAsync(name, () => throw new InvalidOperationException("no CPU model")));

    [Theory]
    [InlineData("Neue Aufnahme.m4a")]
    [InlineData("2026-12-03 0505 - Alt.m4a")]
    public async Task A_cancelled_check_keeps_the_recording(string name)
        => Assert.Equal((true, false), await RunAsync(name, () => Task.FromCanceled<string>(new CancellationToken(true))));

    [Theory]
    [InlineData("", "Wir treffen uns morgen.", true)]
    [InlineData("[BLANK_AUDIO]", "Wir treffen uns morgen.", true)]   // part of it only: an annotation and no words
    [InlineData("", "Thank you.", false)]                           // what the model makes of noise
    [InlineData("", "", false)]
    public async Task The_CPU_has_the_last_word_on_silence(string card, string cpu, bool distrusted)
    {
        var missed = false;
        Assert.Equal(cpu, await CardSilence.ConfirmAsync(card, () => Task.FromResult(cpu), () => missed = true));
        Assert.Equal(distrusted, missed);
    }

    [Fact] public async Task Speech_from_the_card_is_not_checked()
        => Assert.Equal("Hallo Welt", await CardSilence.ConfirmAsync("Hallo Welt", () => throw new InvalidOperationException(), () => { }));
}
