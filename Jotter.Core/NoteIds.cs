namespace Jotter.Core;

/// <summary>
/// The persistent note id. A recording and its transcript carry the same id in the Drive property <see cref="Property"/>, so every
/// device pairs them by id and not by name: a file name is only a label that any device may change. Files keep their names; the id
/// lives on Drive (and in the sync state of each device). Same rules and same property as the Android app (NoteIds.kt).
/// </summary>
public static class NoteIds
{
    /// <summary>Public custom property (not appProperties: those are private to one OAuth client, and the apps use different ones).</summary>
    public const string Property = "jotterNote";

    public static string New() => Guid.NewGuid().ToString("D");

    /// <summary>Only plain ids are taken from Drive (anything else is treated as missing and replaced).</summary>
    public static bool Valid(string? id) => !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public static bool IsTranscript(string name) => Path.GetExtension(name).Equals(".txt", StringComparison.OrdinalIgnoreCase);

    /// <summary>The name the transcript of the recording <paramref name="audioName"/> has.</summary>
    public static string TranscriptName(string audioName) => Path.GetFileNameWithoutExtension(audioName) + ".txt";

    static string Base(string name) => Path.GetFileNameWithoutExtension(name);

    static readonly System.Text.RegularExpressions.Regex Timed = new(@"^(\d{4}-\d{2}-\d{2} \d{4}h?)(?: \((\d+)\))?((?: - | ).*)?$");

    /// <summary>
    /// A name for another note that has <paramref name="name"/> too: the next free counter of its minute ("2026-12-21 0503 (2) - Title.m4a",
    /// the counter rule of the apps), or " (2)" before the extension for other names.
    /// </summary>
    public static string FreeName(string name, ISet<string> taken)
    {
        var ext = Path.GetExtension(name);
        var m = Timed.Match(Base(name));
        for (var n = 2; ; n++)
        {
            var candidate = m.Success ? $"{m.Groups[1].Value} ({n}){m.Groups[3].Value}{ext}" : $"{Base(name)} ({n}){ext}";
            if (!taken.Contains(candidate)) return candidate;
        }
    }
    static bool SameBase(string a, string b) => Base(a).Equals(Base(b), StringComparison.OrdinalIgnoreCase);

    public record Item(string Id, string Name, DateTime Created, string? NoteId);

    /// <summary>
    /// Makes the ids of the files in the Drive folder consistent and returns the ones that have to change (Drive file id to note id):
    /// <list type="number">
    /// <item>A file without an id (uploaded before ids existed, or by an older version) takes the id of the file of the same name
    /// (recording or transcript), or a new one. This is the migration: nothing is renamed, the pairing of today's names becomes the id.</item>
    /// <item>One recording and one transcript per id. Another file with the same id (a copy, Drive's "Make a copy" keeps the properties)
    /// becomes a note of its own; its transcript goes with it.</item>
    /// <item>A transcript whose id has no recording, named like a recording without a transcript of its own, takes that recording's id
    /// (two devices gave the pair ids at the same time).</item>
    /// </list>
    /// Settled files give no changes, so this is cheap to run on every sync.
    /// </summary>
    public static Dictionary<string, string> Settle(IReadOnlyList<Item> files, Func<string>? newId = null)
    {
        newId ??= New;
        var ids = files.ToDictionary(f => f.Id, f => Valid(f.NoteId) ? f.NoteId : null);
        var changes = new Dictionary<string, string>();
        void Set(string fileId, string note) { ids[fileId] = note; changes[fileId] = note; }
        var ordered = files.OrderBy(f => f.Created).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();

        // 1. Missing ids: one per name, shared with a file of that name that has one (the recording's first).
        var withId = ordered.Where(f => ids[f.Id] != null).ToLookup(f => Base(f.Name), StringComparer.OrdinalIgnoreCase);   // by name, looked up once per name
        foreach (var g in ordered.Where(f => ids[f.Id] == null).GroupBy(f => Base(f.Name), StringComparer.OrdinalIgnoreCase).ToList())
        {
            var note = withId[g.Key].OrderBy(f => IsTranscript(f.Name)).Select(f => ids[f.Id]).FirstOrDefault() ?? newId();
            foreach (var f in g) Set(f.Id, note);
        }

        // 2. Copies: the oldest recording keeps the id, with the transcript named like it (or else the oldest one).
        foreach (var g in ordered.GroupBy(f => ids[f.Id]!).ToList())
        {
            var audio = g.Where(f => !IsTranscript(f.Name)).ToList();
            var texts = g.Where(f => IsTranscript(f.Name)).ToList();
            if (audio.Count <= 1 && texts.Count <= 1) continue;
            var split = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // name of a recording that became its own note -> its new id
            foreach (var a in audio.Skip(1)) { var n = newId(); Set(a.Id, n); split.TryAdd(Base(a.Name), n); }
            var keeper = audio.FirstOrDefault();
            var stays = keeper == null ? texts.FirstOrDefault()
                : texts.FirstOrDefault(t => SameBase(t.Name, keeper.Name)) ?? texts.FirstOrDefault(t => !split.ContainsKey(Base(t.Name)));
            foreach (var t in texts)
            {
                if (t == stays) continue;
                Set(t.Id, split.Remove(Base(t.Name), out var n) ? n : newId());
            }
        }

        // 3. A lone transcript named like a lone recording: one note.
        // Which notes have a recording or a transcript, and the recordings by name: looked up once instead of a scan per transcript.
        var withAudio = ordered.Where(f => !IsTranscript(f.Name)).Select(f => ids[f.Id]!).ToHashSet();
        var withText = ordered.Where(f => IsTranscript(f.Name)).Select(f => ids[f.Id]!).ToHashSet();
        var audioByBase = ordered.Where(f => !IsTranscript(f.Name)).ToLookup(f => Base(f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var t in ordered.Where(f => IsTranscript(f.Name)).ToList())
        {
            if (withAudio.Contains(ids[t.Id]!)) continue;
            var a = audioByBase[Base(t.Name)].FirstOrDefault(f => !withText.Contains(ids[f.Id]!));
            if (a == null) continue;
            Set(t.Id, ids[a.Id]!);
            withText.Add(ids[a.Id]!);   // that recording has its transcript now: no other one takes it
        }
        return changes;
    }
}
