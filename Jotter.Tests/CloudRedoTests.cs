using System.Net;
using Jotter.Core;
using Xunit;

public class CloudRedoTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    readonly string state = Directory.CreateTempSubdirectory("jotter").FullName;
    public void Dispose() { Directory.Delete(dir, true); Directory.Delete(state, true); }

    sealed class Audio : IAudioTools { public Stream DecodeTo16kWav(string p) => new MemoryStream(); public void NormalizeInPlace(string p) { } }
    sealed class Service(Func<string> answer) : ITranscriber
    {
        public int Calls;
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) { Calls++; return Task.FromResult(answer()); }
    }
    sealed class Title(string t) : ITitleGenerator { public string Generate(string transcript) => t; }

    DateTime now = new(2026, 12, 22, 17, 0, 0, DateTimeKind.Utc);
    TranscriptSources Sources => sources ??= new(Path.Combine(state, "sources.json"));
    TranscriptSources? sources;
    CloudRedoQueue Queue() => new(Path.Combine(state, "redo.json"), () => now);

    static readonly TranscriptSource Local = new(false, "", "large-v3-turbo", Fallback: true);

    static string KeyOf(string txt) => TranscriptSource.Key(Path.GetFileNameWithoutExtension(txt), TranscriptSources.Md5Of(txt));

    /// <summary>A note the local model transcribed because the service was away.</summary>
    string Note(CloudRedoQueue q, string name, bool titled = true)
    {
        var audio = Path.Combine(dir, name + ".m4a"); File.WriteAllText(audio, name);
        var txt = Path.ChangeExtension(audio, ".txt"); File.WriteAllText(txt, "local text of " + name);
        Sources.Set(KeyOf(txt), Local, true);
        q.Add(txt, KeyOf(txt), titled);
        return audio;
    }

    Task Run(CloudRedoQueue q, ITranscriber t, Func<CloudRedoQueue.Work, bool>? may = null, Func<bool>? stop = null) =>
        CloudRedo.RunAsync(q, q.Take(dir, Sources), new NoteProcessor(new Audio(), t, new Title("Better title")), stop ?? (() => false), default, may);

    string[] Files() => Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();
    string Text(string name) => File.ReadAllText(Path.Combine(dir, name + ".txt"));

    [Fact] public async Task A_local_transcript_is_made_again_with_a_new_title()
    {
        var q = Queue();
        Note(q, "2026-12-22 1700 - Local title");
        Assert.False(q.IsDue(dir));   // not in the same moment: the service was just away
        now = now.AddMinutes(2);
        Assert.True(Queue().IsDue(dir));   // also after a restart
        Assert.False(q.IsDue(state));   // another folder
        await Run(q, new Service(() => "The better text."));
        Assert.Equal(["2026-12-22 1700 - Better title.m4a", "2026-12-22 1700 - Better title.txt"], Files());
        Assert.Equal("The better text.", Text("2026-12-22 1700 - Better title"));
        Assert.False(q.IsDue(dir));
    }

    [Fact] public async Task An_edited_transcript_is_left_alone()
    {
        var q = Queue();
        var txt = Path.ChangeExtension(Note(q, "2026-12-22 1700 - A"), ".txt");
        var before = KeyOf(txt);
        File.WriteAllText(txt, "corrected by hand");
        Sources.Move(before, KeyOf(txt));   // as the app does: the source stays "fallback"
        var s = new Service(() => "The better text.");
        await Run(q, s);
        Assert.Equal(0, s.Calls);
        Assert.Equal("corrected by hand", Text("2026-12-22 1700 - A"));
        Assert.Empty(q.Take(dir, Sources));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task A_title_of_the_user_is_kept(bool renamedLater)
    {
        var q = Queue();
        var audio = Note(q, "2026-12-22 1700 - A", titled: renamedLater);
        var name = "2026-12-22 1700 - A";
        if (renamedLater)
        {
            name = "2026-12-22 1700 - My title";
            File.Move(audio, Path.Combine(dir, name + ".m4a")); File.Move(Path.ChangeExtension(audio, ".txt"), Path.Combine(dir, name + ".txt"));
        }
        await Run(q, new Service(() => "The better text."));
        Assert.Equal([name + ".m4a", name + ".txt"], Files());
        Assert.Equal("The better text.", Text(name));
    }

    [Fact] public async Task An_edit_during_the_request_wins()
    {
        var q = Queue();
        var txt = Path.ChangeExtension(Note(q, "2026-12-22 1700 - A"), ".txt");
        await Run(q, new Service(() => { File.WriteAllText(txt, "corrected by hand"); return "The better text."; }));
        Assert.Equal("corrected by hand", Text("2026-12-22 1700 - A"));
    }

    [Fact] public async Task A_note_in_use_waits()
    {
        var q = Queue();
        Note(q, "2026-12-22 1700 - A");
        await Run(q, new Service(() => "The better text."), may: _ => false);
        Assert.Equal("local text of 2026-12-22 1700 - A", Text("2026-12-22 1700 - A"));
        Assert.Single(q.Take(dir, Sources));
    }

    [Fact] public async Task While_the_service_is_away_the_waits_grow_and_one_try_stands_for_all()
    {
        var q = Queue();
        Note(q, "2026-12-22 1700 - A"); Note(q, "2026-12-22 1701 - B");
        var s = new Service(() => throw new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable));
        var waits = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            while (!q.IsDue(dir)) { now = now.AddMinutes(1); if (waits.Count > 0) waits[^1]++; }
            await Run(q, s);
            waits.Add(0);
        }
        Assert.Equal([5, 15, 30, 60, 0], waits);
        Assert.Equal(5, s.Calls);
        q.ServiceWorks();   // a new recording went through
        Assert.True(q.IsDue(dir));
    }

    [Fact] public async Task A_note_is_not_tried_forever()
    {
        var q = Queue();
        Note(q, "2026-12-22 1700 - A");
        var s = new Service(() => throw new TimeoutException());
        for (var i = 0; i < 30; i++) { now = now.AddHours(2); if (q.IsDue(dir)) await Run(q, s); }
        Assert.Equal(CloudRedoQueue.MaxAttempts, s.Calls);
        q.Reset();
        Assert.True(q.IsDue(dir));
    }

    [Fact] public async Task No_connection_does_not_use_up_the_tries()
    {
        var q = Queue();
        Note(q, "2026-12-22 1700 - A");
        for (var i = 0; i < 30; i++)
        {
            now = now.AddMinutes(10);
            Assert.True(q.IsDue(dir));
            await Run(q, new Service(() => throw new HttpRequestException("No such host")));
        }
    }

    [Fact] public async Task A_refused_key_stops_until_the_settings_change()
    {
        var q = Queue();
        Note(q, "2026-12-22 1700 - A");
        await Run(q, new Service(() => throw new HttpRequestException("invalid key", null, HttpStatusCode.Unauthorized)));
        now = now.AddDays(3);
        Assert.False(q.IsDue(dir));
        q.Reset();
        Assert.True(q.IsDue(dir));
    }

    [Fact] public async Task Stop_leaves_the_rest_for_later()
    {
        var q = Queue();
        Note(q, "2026-12-22 1700 - A");
        var s = new Service(() => "The better text.");
        await Run(q, s, stop: () => true);
        Assert.Equal(0, s.Calls);
        Assert.Single(q.Take(dir, Sources));
    }

    [Fact] public async Task The_fallback_names_the_reason()
    {
        Exception? why = null;
        var t = new FallbackTranscriber(new Service(() => throw new TaskCanceledException("timeout")), new Service(() => "local"), _ => { }, null, ex => why = ex);
        Assert.Equal("local", await t.TranscribeAsync(new MemoryStream()));
        Assert.Equal(CloudFailure.Busy, CloudFailures.Of(why));
        Assert.Equal(CloudFailure.Offline, CloudFailures.Of(new InvalidOperationException("API title failed", new HttpRequestException("no host"))));
        Assert.Equal(CloudFailure.Rejected, CloudFailures.Of(new InvalidOperationException("no text")));
    }
}
