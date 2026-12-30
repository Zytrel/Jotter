using Jotter.Core;
using Jotter.Local;

namespace Jotter.Tests;

/// <summary>"Retranscribe with a stronger model" without the window: which notes it takes, and when it leaves them as they are.</summary>
public class StrongerRedoTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    readonly string state = Directory.CreateTempSubdirectory("jotter").FullName;
    public void Dispose() { Directory.Delete(dir, true); Directory.Delete(state, true); }

    sealed class Audio : IAudioTools { public Stream DecodeTo16kWav(string p) => new MemoryStream(); public void NormalizeInPlace(string p) { } }
    sealed class Model(Func<string> answer) : ITranscriber
    {
        public int Calls;
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) { Calls++; return Task.FromResult(answer()); }
    }
    sealed class Title : ITitleGenerator { public string Generate(string transcript) => throw new InvalidOperationException("The title stays."); }

    const string Name = "2026-12-22 1700 - A";
    const string Turbo = "large-v3-turbo";
    static readonly TranscriptSource Small = new(false, "CPU", "small"), Groq = new(true, "Groq", "whisper-large-v3");

    TranscriptSources Sources => sources ??= new(Path.Combine(state, "sources.json"));
    TranscriptSources? sources;
    StrongerRedo Redo() => new(Path.Combine(state, "stronger.json"));

    static string KeyOf(string txt) => TranscriptSource.Key(Path.GetFileNameWithoutExtension(txt), TranscriptSources.Md5Of(txt));
    string Txt(string name = Name) => Path.Combine(dir, name + ".txt");
    string Text(string name = Name) => File.ReadAllText(Txt(name));

    void Note(TranscriptSource? by, string name = Name, bool asMade = true)
    {
        File.WriteAllText(Path.Combine(dir, name + ".m4a"), name);
        File.WriteAllText(Txt(name), "weak text of " + name);
        if (by != null) Sources.Set(KeyOf(Txt(name)), by, true, asMade);
    }

    string[] Found(string model = Turbo) => Redo().Find(dir, Sources, model).Select(w => Path.GetFileNameWithoutExtension(w.AudioPath)).ToArray();

    Task<StrongerRedo.Outcome> Run(StrongerRedo r, ITranscriber t, string by = Turbo, Func<StrongerRedo.Work, bool>? may = null, Func<bool>? stop = null) =>
        r.RunAsync(r.Find(dir, Sources, Turbo), new NoteProcessor(new Audio(), t, new Title())
            { TranscriptWritten = (txt, _) => Sources.Set(KeyOf(txt), new(false, "GPU", by), true, true) },
            () => new(false, "GPU", by), stop ?? (() => false), default, may);

    [Theory]
    [InlineData("local|CPU|small", "large-v3-turbo", true)]
    [InlineData("fallback|CPU|small", "large-v3-turbo", true)]
    [InlineData("local|GPU|large-v3-turbo", "large-v3-turbo", false)]
    [InlineData("local|GPU|large-v3-turbo", "small", false)]
    [InlineData("local|GPU|large-v3-turbo", "large-v3", true)]
    [InlineData("local|GPU|large-v3-turbo", "parakeet-v3", false)]   // only the other way round: no change back and forth
    [InlineData("local|GPU|parakeet-v3", "large-v3-turbo", true)]
    [InlineData("local|GPU|medium", "parakeet-v3", true)]
    [InlineData("local|GPU|parakeet-v3", "medium", false)]
    [InlineData("local|GPU|parakeet-v3", "large-v3", true)]
    [InlineData("local|CPU|Parakeet v3", "large-v3-turbo", true)]   // the phone's name for it
    [InlineData("cloud|Groq|whisper-large-v3", "large-v3-turbo", true)]
    [InlineData("cloud|OpenAI|gpt-transcribe", "parakeet-v3", true)]
    [InlineData("cloud|Groq|whisper-large-v3", "medium", false)]
    [InlineData("cloud|Groq|whisper-large-v3", "small", false)]
    [InlineData("local|GPU|model-of-the-future", "large-v3", false)]
    public void Only_a_stronger_model_replaces_a_transcript(string made, string model, bool again)
    {
        Note(TranscriptSource.Decode(made));
        Assert.Equal(again ? [Name] : [], Found(model));
    }

    [Fact] public void Every_model_of_the_settings_has_its_place() => Assert.All(WhisperModels.All, m => Assert.NotNull(ModelStrength.Of(m.Id)));

    [Fact] public void Notes_nobody_can_vouch_for_are_left_alone()
    {
        Note(null, "2026-12-22 1701 - Unknown source");
        Note(Small, "2026-12-22 1702 - Maybe edited", asMade: false);
        Note(Small, "Recording without a name of ours");
        Note(Small, "2026-12-22 1703 - Edited");
        var txt = Txt("2026-12-22 1703 - Edited");
        var before = KeyOf(txt);
        File.WriteAllText(txt, "corrected by hand"); Sources.Move(before, KeyOf(txt));
        Assert.True(Sources.Get(KeyOf(txt)).Source is { Edited: true, Model: "small" });
        Note(Small, "2026-12-22 1704 - Edited elsewhere");
        File.WriteAllText(Txt("2026-12-22 1704 - Edited elsewhere"), "corrected in another program");
        Note(Small, "2026-12-22 1705 - Recording is gone");
        File.Delete(Path.Combine(dir, "2026-12-22 1705 - Recording is gone.m4a"));
        Assert.Empty(Found());
    }

    [Fact] public async Task The_text_is_replaced_and_everything_else_stays()
    {
        Note(Small); Note(Groq, "2026-12-23 0800 - B");
        Assert.Equal(["2026-12-23 0800 - B", Name], Found());   // the newest first
        var t = new Model(() => "The better text of this note.");
        Assert.Equal(new(2, false), await Run(Redo(), t));
        Assert.Equal("The better text of this note.", Text());
        Assert.Equal([Name + ".m4a", Name + ".txt", "2026-12-23 0800 - B.m4a", "2026-12-23 0800 - B.txt"], Directory.GetFiles(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("weak text of " + Name, File.ReadAllText(Path.Combine(dir, DriveSync.ReplacedFolder, Name + ".txt")));
        Assert.Empty(Found());   // done once and for all
        Assert.Equal(2, t.Calls);
    }

    [Theory, InlineData(""), InlineData("Weak.")]   // nothing heard; a small part of what there was
    public async Task Less_text_never_replaces_more(string heard)
    {
        Note(Small);
        Assert.Equal(new(0, false), await Run(Redo(), new Model(() => heard)));
        Assert.Equal("weak text of " + Name, Text());
        Assert.True(File.Exists(Path.Combine(dir, Name + ".m4a")));
        Assert.Empty(Found());                       // also after a restart
        Assert.Empty(Found("parakeet-v3"));
        Assert.Equal([Name], Found("large-v3"));     // a still stronger one may try
    }

    [Fact] public async Task A_weaker_model_that_stood_in_changes_nothing_and_ends_the_run()
    {
        Note(Small); Note(Small, "2026-12-23 0800 - B");
        var t = new Model(() => "Text of the model on the CPU, long enough.");
        Assert.Equal(new(0, true), await Run(Redo(), t, by: "small"));
        Assert.Equal(1, t.Calls);
        Assert.Equal("weak text of " + Name, Text());
        Assert.Equal(2, Found().Length);
    }

    [Fact] public async Task An_edit_during_the_run_wins()
    {
        Note(Small);
        await Run(Redo(), new Model(() => { File.WriteAllText(Txt(), "corrected by hand"); return "The better text of this note."; }));
        Assert.Equal("corrected by hand", Text());
        Assert.False(Directory.Exists(Path.Combine(dir, DriveSync.ReplacedFolder)));
    }

    [Fact] public async Task A_note_in_use_waits()
    {
        Note(Small);
        await Run(Redo(), new Model(() => "The better text of this note."), may: _ => false);
        Assert.Equal("weak text of " + Name, Text());
        Assert.Equal([Name], Found());
    }

    [Fact] public async Task Errors_end_the_run_and_a_note_is_not_tried_forever()
    {
        Note(Small);
        var r = Redo();
        var t = new Model(() => throw new InvalidOperationException("The graphics card failed"));
        for (var i = 0; i < 10; i++) await Run(r, t);
        Assert.Equal(StrongerRedo.MaxErrors, t.Calls);
        Assert.Equal([Name], Found());   // the next start tries again
        Note(Small, "2026-12-23 0800 - B");
        Assert.Equal(new(0, true), await Run(r, new Model(() => throw new ModelLoadException("no file"))));
    }

    // ---- What Drive says about transcripts of other devices and of earlier versions ----

    static DriveFile File_(int writtenBefore, bool known = true)
    {
        var created = new DateTime(2026, 12, 22, 17, 0, 0, DateTimeKind.Utc);
        return new("id", Name + ".txt", "text/plain", 5, new string('a', 32), created, created.AddDays(2)) { Edited = known ? created.AddSeconds(-writtenBefore) : null };
    }

    [Theory]
    [InlineData(20, true)]            // written, then uploaded
    [InlineData(-60, false)]          // changed after the first upload
    [InlineData(3 * 3600, false)]     // uploaded again long after it was written: an edit may lie before that
    public void Drive_shows_whether_a_text_was_changed(int writtenBefore, bool asMade) => Assert.Equal(asMade, TranscriptSources.UploadedAsMade(File_(writtenBefore)));

    [Fact] public async Task A_transcript_of_the_phone_is_taken_unless_it_was_edited_there()
    {
        async Task<bool> AsMade(DriveFile f, TranscriptSource by, TranscriptSource? known = null)
        {
            var s = new TranscriptSources(Path.Combine(state, Guid.NewGuid() + ".json"));
            var key = TranscriptSource.Key(Name, f.Md5);
            if (known != null) s.Set(key, known, false);
            await s.SyncAsync(null!, [f with { Source = TranscriptSource.ToProperty(f.Md5, by) }]);
            Assert.Equal(by, s.Get(key).Source);
            return s.IsAsMade(key);
        }
        Assert.True(await AsMade(File_(20), Groq));
        Assert.True(await AsMade(File_(20), Groq, known: Groq));   // known since an earlier version
        Assert.False(await AsMade(File_(20), Groq with { Edited = true }));   // edited before its first upload
        Assert.False(await AsMade(File_(-60), Groq));
        Assert.False(await AsMade(File_(20, known: false), Groq));
        Assert.False(TranscriptSources.UploadedAsMade(File_(20, known: false)));
    }
}
