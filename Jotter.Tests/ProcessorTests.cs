using Jotter.Core;

public class ProcessorTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    public ProcessorTests() => NoteProcessor.StableCheck = TimeSpan.FromMilliseconds(20);
    public void Dispose() => Directory.Delete(dir, true);

    sealed class OrderAudio(List<string> log) : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) { log.Add("decode"); return new MemoryStream(); }
        public void NormalizeInPlace(string path) { }
        public void EditInPlace(string path, bool normalize, bool trim, string? backupPath = null) => log.Add("edit");
    }

    [Fact] public async Task Audio_edits_run_before_the_transcription()
    {
        var log = new List<string>();
        await new NoteProcessor(new OrderAudio(log), new FakeTranscriber("Etwas Text hier."), new HeuristicTitleGenerator())
            .ProcessAsync(Make("Neue Aufnahme.m4a"));
        Assert.Equal(["edit", "decode"], log);
    }

    sealed class MissingEditsAudio(List<string> log, Exception? failure = null) : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) { log.Add("decode"); return new MemoryStream(); }
        public void NormalizeInPlace(string path) { }
        public bool AddMissingEdits(string path, bool normalize, bool trim, Func<string?> backup)
        {
            log.Add($"edit {normalize} {trim} {Path.GetFileName(backup())}");
            File.AppendAllText(path, "edited");
            if (failure != null) throw failure;
            return true;
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Re_transcribing_a_note_first_adds_the_edits_it_has_not_had(bool fails)
    {
        var log = new List<string>();
        var path = Make("2026-12-03 0505 - Alter Titel.m4a");
        var backup = new OriginalBackup(Path.Combine(dir, "Backup"));
        NoteProcessor Processor(bool trim) => new(new MissingEditsAudio(log, fails ? new InvalidOperationException("codec") : null),
            new FakeTranscriber("Etwas Text hier."), new HeuristicTitleGenerator(), backup: backup) { Normalize = false, Trim = trim };

        // Only when it is asked for (the button): not for a recording without transcript, or the online redo of a local transcript.
        await Processor(true).RetranscribeAsync(path);
        path = (await Processor(true).RetranscribeAndRenameAsync(path)).AudioPath;
        path = (await Processor(false).RetranscribeAndRenameAsync(path, addMissingEdits: true)).AudioPath;   // everything switched off
        Assert.Equal(["decode", "decode", "decode"], log);

        log.Clear();
        var name = Path.GetFileName(path);
        var result = await Processor(true).RetranscribeAndRenameAsync(path, addMissingEdits: true);
        Assert.Equal([$"edit False True {name}", "decode"], log);
        Assert.Equal("Etwas Text hier.", result.Text);   // also when the edit failed
    }

    sealed class FakeAudio : IAudioTools
    {
        public int Normalized;
        public Stream DecodeTo16kWav(string path) => new MemoryStream();
        public void NormalizeInPlace(string path) => Normalized++;
    }
    sealed class FakeTranscriber(string text) : ITranscriber
    {
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => Task.FromResult(text);
    }

    static readonly DateTime T = new(2026, 12, 3, 5, 5, 0);

    string Make(string name)
    {
        var p = Path.Combine(dir, name);
        File.WriteAllText(p, "x");
        File.SetCreationTime(p, T); File.SetLastWriteTime(p, T);
        return p;
    }

    sealed class CancelAfterTranscribe(CancellationTokenSource cts) : ITranscriber
    {
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) { cts.Cancel(); return Task.FromResult("Etwas Text hier."); }
    }

    sealed class DeclickingAudio : IAudioTools
    {
        public readonly List<(bool Normalize, bool Trim)> Edits = new();
        public Stream DecodeTo16kWav(string path) => new MemoryStream();
        public void NormalizeInPlace(string path) { }
        public void EditInPlace(string path, bool normalize, bool trim, string? backupPath = null) => Edits.Add((normalize, trim));
        public bool Declick { get; init; }
    }

    [Fact] public async Task De_click_alone_still_edits_new_recordings()
    {
        // With "Normalize volume" and "Trim silence" both off, the edit used to be skipped altogether, thumps included.
        var on = new DeclickingAudio { Declick = true };
        await new NoteProcessor(on, new FakeTranscriber("Etwas Text hier."), new HeuristicTitleGenerator()) { Normalize = false, Trim = false }.ProcessAsync(Make("Neue Aufnahme.m4a"));
        Assert.Equal([(false, false)], on.Edits);
        var off = new DeclickingAudio();
        await new NoteProcessor(off, new FakeTranscriber("Etwas Text hier."), new HeuristicTitleGenerator()) { Normalize = false, Trim = false }.ProcessAsync(Make("Neue Aufnahme 2.m4a"));
        Assert.Empty(off.Edits);
    }

    [Fact] public async Task Cancel_leaves_original_name_content_and_no_transcript()
    {
        using var cts = new CancellationTokenSource();
        var audio = new FakeAudio();
        var proc = new NoteProcessor(audio, new CancelAfterTranscribe(cts), new HeuristicTitleGenerator());
        var path = Make("Neue Aufnahme.m4a");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => proc.ProcessAsync(path, cts.Token));
        Assert.True(File.Exists(path));
        Assert.Equal("x", File.ReadAllText(path));
        Assert.Equal(1, audio.Normalized);   // the audio edit comes before the transcription
        Assert.Equal([path], Directory.GetFiles(dir));   // no .txt, no .tmp, no renamed file
    }

    [Fact] public async Task Cancelled_retranscribe_keeps_old_transcript()
    {
        using var cts = new CancellationTokenSource();
        var path = Make("2026-12-03 0505 - Alt.m4a");
        var txt = Path.ChangeExtension(path, ".txt"); File.WriteAllText(txt, "alter Text");
        var proc = new NoteProcessor(new FakeAudio(), new CancelAfterTranscribe(cts), new HeuristicTitleGenerator());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => proc.RetranscribeAsync(path, cts.Token));
        Assert.Equal("alter Text", File.ReadAllText(txt));
    }

    /// <summary>Simulates a recording that is still being synced: the file grows while it is transcribed.</summary>
    sealed class GrowingTranscriber(string path, string text) : ITranscriber
    {
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default)
        {
            File.AppendAllText(path, "more audio");
            return Task.FromResult(text);
        }
    }

    [Fact] public async Task Named_recording_that_grows_and_looks_silent_is_an_error_not_no_speech()
    {
        var path = Make("2026-12-03 0505 - Synced.m4a");
        var proc = new NoteProcessor(new FakeAudio(), new GrowingTranscriber(path, ""), new HeuristicTitleGenerator());
        // NoSpeechException would make the scan remember the file as silent; an IOException leaves it queued.
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => proc.RetranscribeAsync(path));
        Assert.IsType<IOException>(ex);
        Assert.False(File.Exists(Path.ChangeExtension(path, ".txt")));
    }

    [Fact] public async Task Retranscribe_and_rename_leaves_a_growing_recording_untouched()
    {
        var path = Make("2026-12-03 0505 - Alt.m4a");
        var txt = Path.ChangeExtension(path, ".txt"); File.WriteAllText(txt, "alter Text");
        var proc = new NoteProcessor(new FakeAudio(), new GrowingTranscriber(path, "Ganz neuer Inhalt der Notiz."), new HeuristicTitleGenerator());
        await Assert.ThrowsAsync<IOException>(() => proc.RetranscribeAndRenameAsync(path));
        Assert.True(File.Exists(path));
        Assert.Equal("alter Text", File.ReadAllText(txt));
        Assert.Equal(2, Directory.GetFiles(dir).Length);
    }

    sealed class FlakyTranscriber : ITranscriber
    {
        public bool Fail = true;
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default)
            => Fail ? throw new IOException("boom") : Task.FromResult("Nochmal versucht, jetzt klappt es.");
    }

    [Fact] public async Task Failed_file_stays_unnamed_and_succeeds_on_retry()
    {
        var t = new FlakyTranscriber();
        var proc = new NoteProcessor(new FakeAudio(), t, new HeuristicTitleGenerator());
        var path = Make("Neue Aufnahme.m4a");
        await Assert.ThrowsAsync<IOException>(() => proc.ProcessAsync(path));
        Assert.Equal([path], NoteProcessor.FindNew(dir));   // still queued, so Retry (= scan again) picks it up
        t.Fail = false;
        var r = await proc.ProcessAsync(NoteProcessor.FindNew(dir).Single());
        Assert.NotNull(r.NewPath);
        Assert.Empty(NoteProcessor.FindNew(dir));
    }

    [Fact] public async Task Processing_removes_the_superseded_transcript_under_the_old_name()
    {
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber("Kratzen verstärkt Juckreiz."), new HeuristicTitleGenerator());
        var path = Make("Recording 2026-12-06 06-21.m4a");
        File.WriteAllText(Path.ChangeExtension(path, ".txt"), "old");
        var r = await proc.ProcessAsync(path);
        Assert.False(File.Exists(Path.ChangeExtension(path, ".txt")));
        Assert.True(File.Exists(Path.ChangeExtension(r.NewPath!, ".txt")));
        Assert.Empty(NoteProcessor.FindOrphanTranscripts(dir));
    }

    /// <summary>Something happens while the title is being made.</summary>
    sealed class SlowTitle(Action meanwhile) : ITitleGenerator { public string Generate(string transcript) { meanwhile(); return "Old suggestion"; } }

    [Fact] public async Task A_late_title_cannot_rename_a_note_whose_text_changed()
    {
        var path = Make("2026-12-03 0505 - Cloud.m4a");
        var txt = Path.ChangeExtension(path, ".txt");
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber(""), new SlowTitle(() => File.WriteAllText(txt, "Two")));
        File.WriteAllText(txt, "One");
        await Assert.ThrowsAsync<NoteInUseException>(() => proc.RetitleAsync(path));
        Assert.True(File.Exists(path));
        Assert.Equal("Two", File.ReadAllText(txt));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task An_orphan_must_still_be_the_same_orphan_before_it_gets_a_title(bool audioArrives)
    {
        var txt = Path.Combine(dir, "Recording.txt");
        File.WriteAllText(txt, "One");
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber(""), new SlowTitle(() =>
        {
            if (audioArrives) Make("Recording.wav"); else File.WriteAllText(txt, "Two");
        }));
        await Assert.ThrowsAsync<NoteInUseException>(() => proc.RetitleTranscriptAsync(txt));
        Assert.Equal(audioArrives ? "One" : "Two", File.ReadAllText(txt));
    }

    [Fact] public async Task A_waiting_transcription_does_not_replace_an_edit_even_with_the_same_timestamp_and_size()
    {
        var path = Make("Recording.m4a");
        var txt = Path.ChangeExtension(path, ".txt");
        File.WriteAllText(txt, "One");
        var stamp = File.GetLastWriteTimeUtc(txt);
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber("A long enough sentence."), new HeuristicTitleGenerator());
        var heard = await proc.HearAsync(path);
        var cache = Path.Combine(dir, "heard.json");
        new HeardStore(cache).Add(heard);
        var waiting = Assert.IsType<NoteProcessor.Heard>(new HeardStore(cache).Find(path));
        File.WriteAllText(txt, "Two");
        File.SetLastWriteTimeUtc(txt, stamp);
        await Assert.ThrowsAsync<NoteInUseException>(() => proc.FinishAsync(waiting));
        Assert.True(File.Exists(path));
        Assert.Equal("Two", File.ReadAllText(txt));
        Assert.Null(new HeardStore(cache).Find(path));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Reprocessing_keeps_a_transcript_that_arrived_meanwhile(bool rename)
    {
        var path = Make("2026-12-03 0505 - Test.m4a");
        var txt = Path.ChangeExtension(path, ".txt");
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber("A long enough sentence."), new HeuristicTitleGenerator());
        bool Allow() { File.WriteAllText(txt, "New"); return true; }
        if (rename) await Assert.ThrowsAsync<NoteInUseException>(() => proc.RetranscribeAndRenameAsync(path, mayReplace: Allow));
        else await Assert.ThrowsAsync<NoteInUseException>(() => proc.RetranscribeAsync(path, mayReplace: Allow));
        Assert.True(File.Exists(path));
        Assert.Equal("New", File.ReadAllText(txt));
    }

    [Fact] public void Transcripts_without_recording_are_found_as_orphans()
    {
        Make("2026-12-03 0505 - A.m4a");
        File.WriteAllText(Path.Combine(dir, "2026-12-03 0505 - A.txt"), "t");
        File.WriteAllText(Path.Combine(dir, "Recording 2026-12-06 06-32.txt"), "t");
        Assert.Equal(["Recording 2026-12-06 06-32"], NoteProcessor.FindOrphanTranscripts(dir));
    }

    [Fact] public async Task Transcript_only_notes_are_renamed_by_their_text_with_date_and_counter()
    {
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber(""), new HeuristicTitleGenerator());
        File.WriteAllText(Path.Combine(dir, "Recording 2026-12-06 06-21.txt"), "Kratzen verstärkt Juckreiz.");
        File.WriteAllText(Path.Combine(dir, "Recording 2026-12-06 06-21 (1).txt"), "Kratzen verstärkt Juckreiz.");
        File.WriteAllText(Path.Combine(dir, "2026-12-06 0621 - Kratzen verstärkt Juckreiz.txt"), "keep");
        File.WriteAllText(Path.Combine(dir, "2026-12-03 0505 - Fertig.txt"), "named orphan stays");
        var todo = NoteProcessor.FindUnnamedOrphanTranscripts(dir).ToList();
        Assert.Equal(2, todo.Count);
        foreach (var t in todo) await proc.RetitleTranscriptAsync(t);
        var names = Directory.EnumerateFiles(dir).Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.Equal(4, names.Count);
        Assert.Contains("2026-12-06 0621 (2) - Kratzen verstärkt Juckreiz.txt", names);
        Assert.Contains("2026-12-06 0621 (3) - Kratzen verstärkt Juckreiz.txt", names);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(dir, "2026-12-06 0621 - Kratzen verstärkt Juckreiz.txt")));
        Assert.Empty(NoteProcessor.FindUnnamedOrphanTranscripts(dir));
    }

    [Fact] public async Task Empty_transcript_only_note_is_not_renamed()
    {
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber(""), new HeuristicTitleGenerator());
        var p = Path.Combine(dir, "Recording 2026-12-06 06-32.txt");
        File.WriteAllText(p, " ");
        await Assert.ThrowsAsync<NoSpeechException>(() => proc.RetitleTranscriptAsync(p));
        Assert.True(File.Exists(p));
    }

    [Fact] public async Task RenamesAndWritesTranscript()
    {
        var audio = new FakeAudio();
        var proc = new NoteProcessor(audio, new FakeTranscriber("Kratzen verstärkt Juckreiz."), new HeuristicTitleGenerator());
        var r = await proc.ProcessAsync(Make("Neue Aufnahme.m4a"));
        Assert.Equal(Path.Combine(dir, "2026-12-03 0505 - Kratzen verstärkt Juckreiz.m4a"), r.NewPath);
        Assert.True(File.Exists(r.NewPath));
        Assert.Equal("Kratzen verstärkt Juckreiz.", File.ReadAllText(Path.ChangeExtension(r.NewPath!, ".txt")));
        Assert.Equal(1, audio.Normalized);
    }

    [Fact] public async Task SameMinuteGetsCounter()
    {
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber("Hello world today."), new HeuristicTitleGenerator());
        await proc.ProcessAsync(Make("a.m4a"));
        var r = await proc.ProcessAsync(Make("b.m4a"));
        Assert.EndsWith("2026-12-03 0505 (2) - Hello world today.m4a", r.NewPath);
    }

    /// <summary>Six seconds of faint noise as a WAV, with half a second of louder sound at two seconds when <paramref name="word"/>.</summary>
    static MemoryStream Noise(bool word)
    {
        const int rate = 16000, count = rate * 6;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + count * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(count * 2);
        var random = new Random(1);
        for (int i = 0; i < count; i++) w.Write((short)((random.NextDouble() - 0.5) * (word && i >= rate * 2 && i < rate * 5 / 2 ? 400 : 40)));
        ms.Position = 0;
        return ms;
    }

    sealed class WavAudio(Func<Stream> wav) : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) => wav();
        public void NormalizeInPlace(string path) { }
    }

    [Theory]
    [InlineData("Thank you.", false, true)]
    [InlineData("Thank you.", true, false)]             // somebody said something: kept
    [InlineData("Milch kaufen nicht vergessen.", false, false)]   // real words, however quiet the audio: kept
    public async Task Stock_phrase_for_noise_counts_as_no_speech(string text, bool word, bool deleted)
    {
        var p = Make("noise.m4a");
        var r = await new NoteProcessor(new WavAudio(() => Noise(word)), new FakeTranscriber(text), new HeuristicTitleGenerator()).ProcessAsync(p);
        Assert.Equal(deleted, r.Deleted);
        Assert.False(File.Exists(p));
        Assert.Equal(!deleted, r.NewPath != null && File.Exists(r.NewPath));
    }

    [Fact] public async Task Stock_phrase_is_kept_when_the_audio_cannot_be_checked()
    {
        var calls = 0;
        var audio = new WavAudio(() => ++calls == 1 ? Noise(false) : throw new IOException("broken"));
        var r = await new NoteProcessor(audio, new FakeTranscriber("Thank you."), new HeuristicTitleGenerator()).ProcessAsync(Make("noise.m4a"));
        Assert.False(r.Deleted);
    }

    [Fact] public async Task Transcribing_noise_again_keeps_the_existing_transcript()
    {
        var p = Make("2026-12-03 0505 - Note.m4a");
        File.WriteAllText(Path.ChangeExtension(p, ".txt"), "old");
        var proc = new NoteProcessor(new WavAudio(() => Noise(false)), new FakeTranscriber("Thank you."), new HeuristicTitleGenerator());
        await Assert.ThrowsAsync<NoSpeechException>(() => proc.RetranscribeAsync(p));
        Assert.True(File.Exists(p));
        Assert.Equal("old", File.ReadAllText(Path.ChangeExtension(p, ".txt")));
    }

    [Fact] public async Task NoSpeechIsDeleted()
    {
        var audio = new FakeAudio();
        var p = Make("silence.m4a");
        var r = await new NoteProcessor(audio, new FakeTranscriber(""), new HeuristicTitleGenerator()).ProcessAsync(p);
        Assert.True(r.Deleted);
        Assert.False(File.Exists(p));
        Assert.Equal(1, audio.Normalized);   // the audio edit comes before the transcription
    }

    /// <summary>Simulates a recording that is still being synced: the file grows while it is transcribed.</summary>
    sealed class GrowingFileTranscriber(string path, string text) : ITranscriber
    {
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) { File.AppendAllText(path, "more audio"); return Task.FromResult(text); }
    }

    [Theory]
    [InlineData("")]                               // looked silent so far: must not be deleted
    [InlineData("Erster Teil einer Aufnahme.")]    // partial transcript: must not be renamed
    public async Task File_that_changes_during_processing_is_left_untouched(string text)
    {
        var audio = new FakeAudio();
        var p = Make("Wird noch kopiert.m4a");
        var proc = new NoteProcessor(audio, new GrowingFileTranscriber(p, text), new HeuristicTitleGenerator());
        await Assert.ThrowsAsync<IOException>(() => proc.ProcessAsync(p));
        Assert.True(File.Exists(p));
        Assert.Equal("xmore audio", File.ReadAllText(p));
        Assert.Equal(1, audio.Normalized);   // the audio edit comes before the transcription
        Assert.Equal([p], Directory.GetFiles(dir));
        Assert.Equal([p], NoteProcessor.FindNew(dir));   // still queued for the next scan
    }

    [Fact] public async Task Failed_transcript_write_restores_the_original_name()
    {
        var p = Make("Neue Aufnahme.m4a");
        // Block the transcript's temp file with a folder of the same name, so writing the .txt fails after the rename.
        Directory.CreateDirectory(Path.Combine(dir, "2026-12-03 0505 - Kratzen verstärkt Juckreiz.txt.tmp"));
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber("Kratzen verstärkt Juckreiz."), new HeuristicTitleGenerator());
        await Assert.ThrowsAnyAsync<Exception>(() => proc.ProcessAsync(p));
        Assert.True(File.Exists(p));
        Assert.Equal([p], Directory.GetFiles(dir));
        Assert.Equal([p], NoteProcessor.FindNew(dir));
    }

    sealed class BrokenNormalizer : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) => new MemoryStream();
        public void NormalizeInPlace(string path) => throw new InvalidOperationException("unsupported sample rate");
    }

    [Fact] public async Task Failed_normalizing_still_renames_and_writes_transcript()
    {
        var p = Make("Neue Aufnahme.m4a");
        var r = await new NoteProcessor(new BrokenNormalizer(), new FakeTranscriber("Kratzen verstärkt Juckreiz."), new HeuristicTitleGenerator()).ProcessAsync(p);
        Assert.True(File.Exists(r.NewPath));
        Assert.Equal("x", File.ReadAllText(r.NewPath!));   // original audio kept
        Assert.True(File.Exists(Path.ChangeExtension(r.NewPath!, ".txt")));
    }

    [Fact] public void ExistingNamedFilesAreNotProcessedAgain()
    {
        Make("2026-12-03 0505 - Old.m4a"); Make("new.m4a");
        Assert.Equal([Path.Combine(dir, "new.m4a")], NoteProcessor.FindNew(dir));
    }

    [Fact] public void UnclearWordsAreMarked()
    {
        var t = new (string, float)[] { (" Call", .9f), (" Dr", .8f), ("ewes", .2f), (" tomorrow", .9f), (".", .9f) };
        Assert.Equal(" Call (“Drewes”?) tomorrow.", UnclearMarker.Render(t));
        Assert.Equal(" Call („Drewes“?) tomorrow.", UnclearMarker.Render(t, "de"));
    }

    [Fact] public async Task An_untitled_phone_recording_keeps_its_time_and_counter()
    {
        // "2026-12-11 1930 (2)" from the phone or the watch, synced here: the file times are those of the upload (later, often
        // another minute). The name used to lose its time and counter, so Drive saw a new note instead of a rename.
        var first = Make("2026-12-11 1930.m4a");
        var second = Make("2026-12-11 1930 (2).m4a");
        var proc = new NoteProcessor(new FakeAudio(), new FakeTranscriber("Einkaufsliste für morgen."), new HeuristicTitleGenerator()) { Normalize = false };
        var r2 = await proc.ProcessAsync(second);
        var r1 = await proc.ProcessAsync(first);
        Assert.Equal(Path.Combine(dir, "2026-12-11 1930 (2) - Einkaufsliste für morgen.m4a"), r2.NewPath);
        Assert.Equal(Path.Combine(dir, "2026-12-11 1930 - Einkaufsliste für morgen.m4a"), r1.NewPath);
    }
}

public class LlmHelperTests
{
    [Theory]
    [InlineData("spenden motivation demo", "Das ist die Demo zur Spenden Motivation.", "Spenden Motivation Demo")]
    [InlineData("akku vom iphone tauschen", "iPhone ist leer. Ich muss den Akku vom iPhone tauschen.", "Akku vom iPhone tauschen")]
    [InlineData("iPhone Akku tauschen", "der akku", "iPhone Akku tauschen")]
    [InlineData("morgen zahnarzt anrufen", "Morgen muss ich den Zahnarzt anrufen. Ich rufe morgen an.", "Morgen Zahnarzt anrufen")]   // a sentence start proves nothing
    [InlineData("spenden demo", "spenden demo ohne jede großschreibung", "Spenden demo")]
    [InlineData("Call Tom about the move", "call tom about the move", "Call Tom about the move")]
    public void FixesLowercaseTitle(string title, string transcript, string expected) =>
        Assert.Equal(expected, Jotter.Core.TextTasks.FixCase(title, transcript));

    [Fact] public async Task OnlyTheLocalModelGetsTitleExamples()
    {
        var asked = new List<string>();
        Task<string?> Ask(string system, string user, int max, CancellationToken ct) { asked.Add(system); return Task.FromResult<string?>("backup morgen anstoßen"); }
        Assert.Equal("Backup morgen anstoßen", await new Jotter.Core.TextTasks(Ask, new HeuristicTitleGenerator(), wordByWord: true).GenerateAsync("x"));
        await new Jotter.Core.TextTasks(Ask, new HeuristicTitleGenerator()).GenerateAsync("x");
        Assert.Equal([Jotter.Core.TextTasks.LocalTitlePrompt, Jotter.Core.TextTasks.TitlePrompt], asked);
    }

    [Theory]
    [InlineData("Android Liste zwischenspeichern", "Android Liste zwischenspeichern", 2)]   // the second try is fine
    [InlineData("AndroidListCacheSync", "Die Liste in Android zwischenspeichern", 2)]      // odd again: the plain title
    public async Task GluedTitleIsAskedForAgainOnce(string secondAnswer, string expected, int questions)
    {
        var asked = new List<string>();
        Task<string?> Ask(string system, string user, int max, CancellationToken ct)
        {
            asked.Add(system);
            return Task.FromResult<string?>(asked.Count == 1 ? "WearAndroidListSyncOptimizeSync" : secondAnswer);
        }
        var title = await new Jotter.Core.TextTasks(Ask, new HeuristicTitleGenerator()).GenerateAsync("Die Liste in Android zwischenspeichern. Bei Wear den Sync optional machen.");
        Assert.Equal(expected, title);
        Assert.Equal(questions, asked.Count);
    }

    [Fact] public async Task GoodTitleIsNotAskedForAgain()
    {
        var count = 0;
        Task<string?> Ask(string system, string user, int max, CancellationToken ct) { count++; return Task.FromResult<string?>("GitHub Sicherung einrichten"); }
        Assert.Equal("GitHub Sicherung einrichten", await new Jotter.Core.TextTasks(Ask, new HeuristicTitleGenerator()).GenerateAsync("x"));
        Assert.Equal(1, count);
    }

    [Fact] public void CorrectionMustStayCloseToOriginal()
    {
        var orig = "Kratzen verstärkt den Juckreiz (\"Neokreisextremen\"?), bringt ihn erst richtig in Gang.";
        Assert.True(Jotter.Core.TextTasks.IsSafeCorrection(orig, orig.Replace("(\"N", "Zirkus (\"N")));
        Assert.False(Jotter.Core.TextTasks.IsSafeCorrection(orig, "Kurz."));
        Assert.False(Jotter.Core.TextTasks.IsSafeCorrection(orig, null));
    }
}

public class CorrectorTests
{
    // The model gets straight marks and may answer with any; the note keeps those of its language.
    [Theory]
    [InlineData("„", "“", "\"", "\"")]
    [InlineData("“", "”", "„", "\"")]
    [InlineData("\"", "\"", "“", "”")]   // an older transcript stays straight
    [InlineData("„", "“", "'", "'")]
    public async Task CorrectionKeepsTheQuotationMarksOfTheTranscript(string open, string close, string answerOpen, string answerClose)
    {
        var note = $"Er sagte \"Hallo\" und rief ({open}Drewes{close}?) morgen an.";
        string? asked = null;
        var tasks = new TextTasks((_, text, _, _) =>
        {
            asked = text;
            return Task.FromResult<string?>($"Er sagte \"Hallo\" und rief Drews ({answerOpen}Drewes{answerClose}?) morgen an.");
        }, new HeuristicTitleGenerator());
        Assert.Equal($"Er sagte \"Hallo\" und rief Drews ({open}Drewes{close}?) morgen an.", await tasks.CorrectAsync(note));
        Assert.Equal("Er sagte \"Hallo\" und rief (\"Drewes\"?) morgen an.", asked);
    }

    sealed class Fix : ITranscriptCorrector
    {
        public Task<string> CorrectAsync(string t, CancellationToken ct = default) => Task.FromResult(t.Replace("(\"x\"?)", "y (\"x\"?)"));
    }
    sealed class Audio : IAudioTools { public Stream DecodeTo16kWav(string p) => new MemoryStream(); public void NormalizeInPlace(string p) { } }
    sealed class Tr : ITranscriber { public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => Task.FromResult("Call (\"x\"?) tomorrow please."); }

    [Fact] public async Task CorrectionIsWrittenAndTitleIgnoresMarks()
    {
        var dir = Directory.CreateTempSubdirectory("jotter").FullName;
        try
        {
            var p = Path.Combine(dir, "a.m4a"); File.WriteAllText(p, "x");
            var r = await new NoteProcessor(new Audio(), new Tr(), new HeuristicTitleGenerator(), new Fix()).ProcessAsync(p);
            Assert.Equal("Call y (\"x\"?) tomorrow please.", File.ReadAllText(Path.ChangeExtension(r.NewPath!, ".txt")));
            Assert.DoesNotContain("(\"", Path.GetFileName(r.NewPath!));
        }
        finally { Directory.Delete(dir, true); }
    }

    const string Lower = "ich habe heute mit dem entropic support gesprochen und die quota wurde noch nicht erhoeht deshalb warte ich auf eine antwort von denen";

    [Fact] public void DetectsUncasedTranscripts()
    {
        Assert.True(Jotter.Core.TextTasks.IsUncased(Lower));
        Assert.False(Jotter.Core.TextTasks.IsUncased("Ich habe heute mit dem Entropic-Support gesprochen. Die Quota wurde noch nicht erhöht, deshalb warte ich."));
        Assert.True(Jotter.Core.TextTasks.IsUncased("milch"));
        Assert.False(Jotter.Core.TextTasks.IsUncased("Milch"));
        Assert.False(Jotter.Core.TextTasks.IsUncased("1234"));
        Assert.True(Jotter.Core.TextTasks.IsUncased("nach einer neuen aufnahme auf android direkt nach oben in der liste springen"));
        Assert.True(Jotter.Core.TextTasks.IsUncased("morgen die reifen wechseln"));
        Assert.False(Jotter.Core.TextTasks.IsUncased("Morgen die Reifen wechseln"));
        Assert.False(Jotter.Core.TextTasks.IsUncased("morgen die reifen wechseln."));
        Assert.True(Jotter.Core.TextTasks.IsUncased("reifen wechseln"));
    }

    [Fact] public async Task RestoresCaseAndPunctuationWithoutChangingWords()
    {
        var good = "Ich habe heute mit dem Entropic Support gesprochen und die Quota wurde noch nicht erhoeht, deshalb warte ich auf eine Antwort von denen.";
        var tasks = new Jotter.Core.TextTasks((_, _, _, _) => Task.FromResult<string?>(good), new Jotter.Core.HeuristicTitleGenerator());
        Assert.Equal(good, await tasks.CorrectAsync(Lower));
        var bad = new Jotter.Core.TextTasks((_, _, _, _) => Task.FromResult<string?>("Etwas ganz anderes."), new Jotter.Core.HeuristicTitleGenerator());
        Assert.Equal(Lower, await bad.CorrectAsync(Lower));
    }

    [Fact] public void StylePromptOnlyForKnownLanguages()
    {
        Assert.NotNull(Jotter.Core.TextTasks.StylePrompt("de"));
        Assert.NotNull(Jotter.Core.TextTasks.StylePrompt("en"));
        Assert.Null(Jotter.Core.TextTasks.StylePrompt("auto"));
    }

}
