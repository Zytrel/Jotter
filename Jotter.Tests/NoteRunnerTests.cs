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
        var started = new List<int>(); var after = 0;
        var r = await NoteRunner.RunAsync(plan, Proc(new FakeTranscriber(_ => "Ein Text zum Testen.")), noSpeech, new NoSpeechMemory(), () => false, default,
            (i, n, _) => { started.Add(i); Assert.Equal(2, n); }, null, () => after++);
        Assert.Equal(0, r.Errors); Assert.False(r.ModelLoadBlocked);
        Assert.Equal([1, 2], started); Assert.Equal(2, after);
        Assert.Empty(NoteProcessor.FindNew(dir));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_text_that_arrives_during_the_run_stays_and_the_recording_gets_its_title_from_it(bool collect)
    {
        var path = Make("Recording 2026-12-03 05-05.m4a", 5);
        var txt = Path.ChangeExtension(path, ".txt");
        var (noSpeech, failed) = (new NoSpeechMemory(), new NoSpeechMemory());
        var listener = new FakeTranscriber(_ => { File.WriteAllText(txt, "Meine eigenen Worte."); return "Was das Modell gehört hat."; });
        var r = await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), Proc(listener), noSpeech, failed, () => false, default, collect: collect);
        Assert.Equal(0, r.Errors);
        Assert.Equal("Meine eigenen Worte.", File.ReadAllText(Assert.Single(Directory.GetFiles(dir, "2026-12-03 0505 - *.txt"))));
        Assert.Single(Directory.GetFiles(dir, "2026-12-03 0505 - *.m4a"));
        Assert.Equal(2, Directory.GetFiles(dir).Length);
        Assert.False(NoteProcessor.HasPending(dir, noSpeech, failed));   // no later run replaces the text
    }

    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task Text_arriving_while_another_note_is_transcribed_is_kept(bool named, bool collect)
    {
        Make("First.m4a", 1);
        var path = Make("2026-12-03 0505" + (named ? " - Test" : "") + ".m4a", 5);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        Assert.Equal(path, plan.Todo[1]);
        var listener = new FakeTranscriber(n =>
        {
            if (n == 1) File.WriteAllText(Path.ChangeExtension(path, ".txt"), "Vom Handy.");
            return "Text der ersten Aufnahme.";
        });
        var result = await NoteRunner.RunAsync(plan, Proc(listener), noSpeech, new(), () => false, default, collect: collect);
        Assert.Equal(0, result.Errors);
        Assert.Equal(1, listener.Calls);
        var txt = Assert.Single(Directory.GetFiles(dir, "2026-12-03 0505 - *.txt"));
        Assert.Equal("Vom Handy.", File.ReadAllText(txt));
        Assert.True(File.Exists(Path.ChangeExtension(txt, ".m4a")));
        Assert.Empty(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech).Todo);
    }

    [Fact] public async Task A_named_recording_whose_text_arrives_during_the_run_is_no_error()
    {
        var path = Make("2026-12-03 0505 - Test.m4a", 5);
        var txt = Path.ChangeExtension(path, ".txt");
        var (noSpeech, failed) = (new NoSpeechMemory(), new NoSpeechMemory());
        var listener = new FakeTranscriber(_ => { File.WriteAllText(txt, "Vom Handy."); return "Was das Modell gehört hat."; });
        var r = await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), Proc(listener), noSpeech, failed, () => false, default);
        Assert.Equal(0, r.Errors); Assert.False(failed.Contains(path));
        Assert.Equal("Vom Handy.", File.ReadAllText(txt));
    }

    sealed class LoggingTitles(List<string> log) : ITitleGenerator
    {
        public string Generate(string transcript) { lock (log) log.Add("title"); return new HeuristicTitleGenerator().Generate(transcript); }
    }

    [Fact] public async Task Collected_all_transcripts_come_before_the_first_title_and_the_result_is_the_same()
    {
        Make("Neue Aufnahme.m4a", 1); Make("Neue Aufnahme (2).m4a", 2); Make("Neue Aufnahme (3).m4a", 3);
        File.WriteAllText(Path.Combine(dir, "Recording 2026-12-06 06-21.txt"), "Ein Text ohne Aufnahme dazu.");   // gets its title with the others
        var log = new List<string>();
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        Assert.Equal(4, plan.Todo.Count);
        var t = new FakeTranscriber(n => { lock (log) log.Add("speech"); return n == 2 ? "" : $"Text Nummer {n} zum Testen."; });
        var finishing = new List<int>();
        var r = await NoteRunner.RunAsync(plan, new NoteProcessor(new FakeAudio(), t, new LoggingTitles(log)), noSpeech, new NoSpeechMemory(), () => false, default,
            collect: true, onFinishStart: (i, _, _) => finishing.Add(i));
        Assert.Equal(0, r.Errors);
        Assert.Equal(["speech", "speech", "speech", "title", "title", "title"], log);
        Assert.Equal([1, 3], finishing);
        Assert.Empty(NoteProcessor.FindNew(dir));
        Assert.Empty(NoteProcessor.FindUnnamedOrphanTranscripts(dir));
        Assert.Equal(2, Directory.GetFiles(dir, "*.m4a").Length);
        Assert.Equal(3, Directory.GetFiles(dir, "*.txt").Length);
    }

    [Fact] public async Task A_collected_run_that_is_stopped_before_the_titles_leaves_the_recordings_for_the_next_run()
    {
        var a = Make("Neue Aufnahme.m4a", 1); var b = Make("Neue Aufnahme (2).m4a", 2);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var t = new FakeTranscriber(_ => "Ein Text zum Testen.");
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, new NoSpeechMemory(), () => t.Calls == 2, default, collect: true);
        Assert.Equal(0, r.Errors);
        Assert.True(File.Exists(a) && File.Exists(b));
        Assert.Empty(Directory.GetFiles(dir, "*.txt"));
        Assert.Equal(2, NoteProcessor.FindNew(dir).Count());

        await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), Proc(t), noSpeech, new NoSpeechMemory(), () => false, default, collect: true);
        Assert.Empty(NoteProcessor.FindNew(dir));
        Assert.Equal(2, Directory.GetFiles(dir, "*.txt").Length);
    }

    [Fact] public async Task A_stopped_collected_run_continues_with_the_kept_transcripts_instead_of_transcribing_again()
    {
        var a = Make("Neue Aufnahme.m4a", 1); var b = Make("Neue Aufnahme (2).m4a", 2); var c = Make("Neue Aufnahme (3).m4a", 3);
        var file = Path.Combine(Directory.CreateTempSubdirectory("jotter-heard").FullName, "heard.json");
        try
        {
            var noSpeech = new NoSpeechMemory();
            var t = new FakeTranscriber(n => $"Text Nummer {n} zum Testen.");
            // Stopped after the second transcript: nothing is in the audio folder yet, two transcripts wait outside of it.
            await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), Proc(t), noSpeech, new NoSpeechMemory(), () => t.Calls == 2, default, collect: true, kept: new HeardStore(file));
            Assert.Empty(Directory.GetFiles(dir, "*.txt"));
            Assert.True(File.Exists(file));
            Assert.NotNull(new HeardStore(file).Find(a));
            Assert.Null(new HeardStore(file).Find(c));

            // The second recording changes meanwhile: its transcript no longer counts. The app starts again (a new store on the same file).
            File.WriteAllText(b, "other audio");
            var kept = new HeardStore(file);
            var r = await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), Proc(t), noSpeech, new NoSpeechMemory(), () => false, default, collect: true, kept: kept);
            Assert.Equal(0, r.Errors);
            Assert.Equal(4, t.Calls);   // only the changed one and the one never heard, not the first again
            Assert.Empty(NoteProcessor.FindNew(dir));
            Assert.Contains(Directory.GetFiles(dir, "*.txt"), p => File.ReadAllText(p) == "Text Nummer 1 zum Testen.");
            Assert.DoesNotContain(Directory.GetFiles(dir, "*.txt"), p => File.ReadAllText(p) == "Text Nummer 2 zum Testen.");
            Assert.False(File.Exists(file));   // nothing waits any more: no text is left lying outside the folder
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }
    }

    [Fact] public void Waiting_transcripts_are_forgotten_when_their_recording_is_gone_but_not_when_only_its_folder_is_away()
    {
        var here = Make("Neue Aufnahme.m4a", 1); var gone = Make("Neue Aufnahme (2).m4a", 2);
        var away = Path.Combine(dir, "other drive", "Neue Aufnahme.m4a");
        var kept = new HeardStore();
        foreach (var p in new[] { here, gone }) kept.Add(new(p, "Text", (new FileInfo(p).Length, File.GetLastWriteTimeUtc(p)), null, null) { Source = "local|GPU|small" });
        kept.Add(new(away, "Text", (1, DateTime.UtcNow), null, null));
        File.Delete(gone);
        kept.Prune();
        Assert.Equal("local|GPU|small", kept.Find(here)?.Source);
        Assert.Null(kept.Find(gone));
        // The folder comes back with the same file: its transcript is still there.
        Directory.CreateDirectory(Path.GetDirectoryName(away)!);
        File.WriteAllText(away, "x");
        File.SetLastWriteTimeUtc(away, File.GetLastWriteTimeUtc(away));
        Assert.Null(kept.Find(away));   // another file by size and time: not the one that was heard
    }

    [Fact] public async Task A_kept_transcript_is_also_used_by_a_run_that_does_not_collect()
    {
        Make("Neue Aufnahme.m4a", 1); Make("Neue Aufnahme (2).m4a", 2);
        var kept = new HeardStore();
        var noSpeech = new NoSpeechMemory();
        var t = new FakeTranscriber(n => $"Text Nummer {n} zum Testen.");
        await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), Proc(t), noSpeech, new NoSpeechMemory(), () => t.Calls == 2, default, collect: true, kept: kept);
        await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), Proc(t), noSpeech, new NoSpeechMemory(), () => false, default, kept: kept);
        Assert.Equal(2, t.Calls);
        Assert.Equal(2, Directory.GetFiles(dir, "*.txt").Length);
    }

    [Fact] public async Task In_a_collected_run_every_transcript_is_noted_with_what_made_it()
    {
        Make("Neue Aufnahme.m4a", 1); Make("Neue Aufnahme (2).m4a", 2);
        var noSpeech = new NoSpeechMemory();
        var t = new FakeTranscriber(n => $"Text Nummer {n} zum Testen.");
        string? current = null; var written = new List<string>();
        var proc = new NoteProcessor(new FakeAudio(), t, new HeuristicTitleGenerator())
        {
            HeardWith = () => "model " + t.Calls,   // the second recording was heard by something else (the card was full, say)
            FinishingWith = s => current = s,
            TranscriptWritten = (txt, _) => written.Add(File.ReadAllText(txt) + " by " + current),
        };
        await NoteRunner.RunAsync(ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech), proc, noSpeech, new NoSpeechMemory(), () => false, default, collect: true);
        Assert.Equal(["Text Nummer 1 zum Testen. by model 1", "Text Nummer 2 zum Testen. by model 2"], written);
    }

    [Fact] public async Task In_a_collected_run_a_failed_transcript_gets_no_title_and_the_others_do()
    {
        Make("a.m4a", 1); Make("b.m4a", 2);
        var noSpeech = new NoSpeechMemory(); var failed = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var t = new FakeTranscriber(n => n == 1 ? throw new InvalidOperationException("boom") : "Zweiter Text hier.");
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, failed, () => false, default, collect: true);
        Assert.Equal(1, r.Errors);
        Assert.Single(plan.Todo.Where(failed.Contains));
        Assert.Single(NoteProcessor.FindNew(dir));
        Assert.Single(Directory.GetFiles(dir, "*.txt"));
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

    [Fact] public async Task Recordings_deleted_while_they_wait_are_left_out_without_an_error()
    {
        Make("a.m4a", 1); var b = Make("b.m4a", 2); var c = Make("c.m4a", 3); Make("d.m4a", 4);
        var noSpeech = new NoSpeechMemory(); var failed = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        // While the first one is transcribed, the user deletes two that still wait.
        var t = new FakeTranscriber(n => { if (n == 1) { File.Delete(b); File.Delete(c); } return $"Text Nummer {n} zum Testen."; });
        var started = new List<(int, int)>(); var errors = 0;
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, failed, () => false, default,
            (i, n, _) => started.Add((i, n)), _ => errors++);
        Assert.Equal(0, r.Errors); Assert.Equal("", r.LastError); Assert.Equal(0, errors);
        Assert.Equal([(1, 4), (2, 2)], started);   // "recording 2 of 2": the deleted ones no longer count
        Assert.Equal(2, t.Calls);
        Assert.Empty(plan.Todo.Where(failed.Contains));
        Assert.Equal(2, Directory.GetFiles(dir, "*.txt").Length);
    }

    [Fact] public async Task The_recording_deleted_while_it_is_processed_is_no_error_either()
    {
        var a = Make("a.m4a", 1); Make("b.m4a", 2);
        var noSpeech = new NoSpeechMemory(); var failed = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var t = new FakeTranscriber(n => { if (n == 1) File.Delete(a); return $"Text Nummer {n} zum Testen."; });
        var started = new List<(int, int)>(); var errors = 0;
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, failed, () => false, default, (i, n, _) => started.Add((i, n)), onError: _ => errors++);
        Assert.Equal(0, r.Errors); Assert.Equal(0, errors);
        Assert.Equal([(1, 2), (1, 1)], started);
        Assert.Empty(plan.Todo.Where(failed.Contains));
        Assert.Single(Directory.GetFiles(dir, "*.txt"));
    }

    [Fact] public async Task In_a_collected_run_a_recording_deleted_before_its_title_is_left_out_and_its_kept_transcript_forgotten()
    {
        var a = Make("a.m4a", 1); Make("b.m4a", 2);
        var file = Path.Combine(Directory.CreateTempSubdirectory("jotter-heard").FullName, "heard.json");
        try
        {
            var noSpeech = new NoSpeechMemory(); var failed = new NoSpeechMemory();
            var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
            // Both are heard; the first is deleted while the second is transcribed.
            var t = new FakeTranscriber(n => { if (n == 2) File.Delete(a); return $"Text Nummer {n} zum Testen."; });
            var finishing = new List<(int, int)>();
            var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, failed, () => false, default, collect: true,
                onFinishStart: (i, n, _) => finishing.Add((i, n)), kept: new HeardStore(file));
            Assert.Equal(0, r.Errors);
            Assert.Equal([(1, 1)], finishing);
            Assert.Equal("Text Nummer 2 zum Testen.", File.ReadAllText(Assert.Single(Directory.GetFiles(dir, "*.txt"))));
            Assert.False(File.Exists(file));   // no text of the deleted recording is left lying around
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }
    }

    [Fact] public async Task A_folder_that_vanishes_during_the_run_stays_an_error()
    {
        Make("a.m4a", 1); Make("b.m4a", 2);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var t = new FakeTranscriber(n => { Directory.Delete(dir, true); return "Ein Text zum Testen."; });
        try
        {
            var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, new NoSpeechMemory(), () => false, default);
            Assert.Equal(2, r.Errors);
        }
        finally { Directory.CreateDirectory(dir); }
    }

    [Fact] public async Task A_recording_that_is_there_but_fails_stays_an_error_next_to_a_deleted_one()
    {
        Make("a.m4a", 1); var b = Make("b.m4a", 2); Make("c.m4a", 3);
        var noSpeech = new NoSpeechMemory();
        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), noSpeech);
        var t = new FakeTranscriber(n => { if (n == 1) File.Delete(b); return n == 2 ? throw new InvalidOperationException("boom") : "Ein Text zum Testen."; });
        var r = await NoteRunner.RunAsync(plan, Proc(t), noSpeech, new NoSpeechMemory(), () => false, default);
        Assert.Equal(1, r.Errors); Assert.Contains("boom", r.LastError);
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
