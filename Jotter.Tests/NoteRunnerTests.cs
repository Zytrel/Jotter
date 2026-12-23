using Jotter.Core;

public class CancelledRecordingTests
{
    [Fact] public void A_cancelled_recording_waits_while_a_new_one_is_processed()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-cancelled").FullName;
        try
        {
            var old = Path.Combine(dir, "Recording 2026-12-23 12-00.m4a");
            var added = Path.Combine(dir, "Recording 2026-12-23 12-05.m4a");
            File.WriteAllText(old, "a");
            var cancelled = new NoSpeechMemory();
            cancelled.Add(old);
            Assert.False(NoteProcessor.HasPending(dir, new(), new(), cancelled));
            File.WriteAllText(added, "b");
            Assert.True(NoteProcessor.HasPending(dir, new(), new(), cancelled));
            Assert.Equal([added], ScanPlan.Build(NoteProcessor.ListFiles(dir), new(), cancelled).Todo);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class NoteRunnerTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    sealed class FakeAudio : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) => new MemoryStream();
        public void NormalizeInPlace(string path) { }
    }
    sealed class FakeTranscriber(Func<int, string> next) : ITranscriber
    {
        public int Calls;
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => Task.FromResult(next(++Calls));
    }

    string Make(string name, int minute)
    {
        var p = Path.Combine(dir, name);
        File.WriteAllText(p, "x");
        var t = new DateTime(2026, 12, 3, 5, minute, 0);
        File.SetCreationTime(p, t); File.SetLastWriteTime(p, t);
        return p;
    }

    static NoteProcessor Proc(ITranscriber t) => new(new FakeAudio(), t, new HeuristicTitleGenerator());

    [Fact] public async Task Processes_every_new_recording_and_reports()
    {
        Make("Neue Aufnahme.m4a", 1); Make("Neue Aufnahme (2).m4a", 2);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        Assert.Equal(2, plan.Todo.Count);
        var started = new List<int>(); var processed = 0; var after = 0;
        var r = await NoteRunner.RunAsync(plan, Proc(new FakeTranscriber(_ => "Ein Text zum Testen.")), noSpeech, new NoSpeechMemory(), () => false, default,
            (i, n, _) => { started.Add(i); Assert.Equal(2, n); }, _ => processed++, null, () => after++);
        Assert.Equal(0, r.Errors); Assert.False(r.ModelLoadBlocked);
        Assert.Equal([1, 2], started); Assert.Equal(2, processed); Assert.Equal(2, after);
        Assert.Empty(NoteProcessor.FindNew(dir));
    }

    [Fact] public async Task A_failing_file_counts_and_the_run_continues()
    {
        Make("a.m4a", 1); Make("b.m4a", 2);
        var noSpeech = new NoSpeechMemory(); var failed = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var errors = 0;
        var t = new FakeTranscriber(n => n == 1 ? throw new InvalidOperationException("boom") : "Zweiter Text hier.");
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, failed, () => false, default, onError: _ => errors++);
        Assert.Equal(1, r.Errors); Assert.Equal(1, errors);
        Assert.Contains("boom", r.LastError);
        Assert.Equal(2, t.Calls);
        Assert.Single(plan.Todo.Where(failed.Contains));
        var statuses = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech).Statuses(failed);
        Assert.Equal(NoteStatus.Failed, Assert.Single(statuses).Value);   // the other one is done and has no mark
        Assert.Equal(NoteStatus.Waiting, Assert.Single(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech).Statuses(new NoSpeechMemory())).Value);
    }

    [Fact] public async Task Stop_request_ends_the_run_before_the_next_file()
    {
        Make("a.m4a", 1); Make("b.m4a", 2);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var stop = false; var t = new FakeTranscriber(_ => "Text eins hier.");
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, new NoSpeechMemory(), () => stop, default, afterEach: () => stop = true);
        Assert.Equal(1, t.Calls); Assert.Equal(0, r.Errors);
    }

    [Fact] public async Task Model_load_failure_blocks_and_stops()
    {
        Make("a.m4a", 1); Make("b.m4a", 2);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var t = new FakeTranscriber(_ => throw new ModelLoadException("model broken"));
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, new NoSpeechMemory(), () => false, default);
        Assert.True(r.ModelLoadBlocked); Assert.Equal(1, t.Calls); Assert.Equal("model broken", r.LastError);
    }

    [Fact] public async Task No_speech_on_a_named_recording_is_remembered()
    {
        var p = Make("2026-12-03 0505 - Alt.m4a", 5);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        Assert.Contains(p, plan.TranscribeOnly);
        var t = new FakeTranscriber(_ => "");
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, new NoSpeechMemory(), () => false, default);
        Assert.Equal(0, r.Errors); Assert.True(noSpeech.Contains(p));
        Assert.Empty(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech).Todo);
    }

    [Fact] public async Task A_starred_recording_without_speech_is_not_transcribed_again_at_every_start()
    {
        var state = Directory.CreateTempSubdirectory("jotter").FullName;
        try
        {
            var p = Make("Neue Aufnahme.m4a", 5);
            var stars = new Stars(Path.Combine(state, "stars.json"));
            stars.Set("Neue Aufnahme", true);
            var memory = Path.Combine(state, "no-speech.json");
            var t = new FakeTranscriber(_ => "");
            var proc = new NoteProcessor(new FakeAudio(), t, new HeuristicTitleGenerator()) { Stars = stars };

            // Every start of the app begins with an empty memory in RAM; only the file carries over.
            for (var start = 0; start < 3; start++)
            {
                var noSpeech = new NoSpeechMemory(memory);
                var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
                await NoteRunner.RunAsync(plan, proc, noSpeech, new NoSpeechMemory(), () => false, default);
                Assert.False(NoteProcessor.HasPending(dir, noSpeech, new NoSpeechMemory()));
            }
            Assert.True(File.Exists(p));     // the star kept it
            Assert.Equal(1, t.Calls);

            File.WriteAllText(p, "recorded again");   // other content: one more look
            var changed = new NoSpeechMemory(memory);
            await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), changed), proc, changed, new NoSpeechMemory(), () => false, default);
            Assert.Equal(2, t.Calls);
        }
        finally { Directory.Delete(state, true); }
    }
}
