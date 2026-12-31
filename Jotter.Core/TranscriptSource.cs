using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// What made a transcript: the local Whisper model or a cloud service and its model. It is remembered for one note with one
/// text, and shared through Google Drive as a property of the transcript file. android/core TranscriptSource does the same.
/// A local transcript has no provider; that place says what computed it ("GPU" or "CPU", empty when unknown), so that older
/// versions, which read exactly three parts, still understand the value.
/// <paramref name="Fallback"/> marks a local transcript made because the cloud service could not be used, not by choice.
/// <paramref name="Edited"/> says that the user changed the text since. It is written behind the model's name, where older
/// versions show it as part of the name and carry it along.
/// What wrote the title of a note is remembered the same way (<see cref="TitleProperty"/>), only that it belongs to the title
/// instead of the text: with another title, given by hand or by any other app, nothing is said about it any more.
/// </summary>
public sealed record TranscriptSource(bool Cloud, string Provider, string Model, bool Fallback = false, bool Edited = false)
{
    const string EditedMark = " (edited)";
    /// <summary>The Drive property of a transcript file.</summary>
    public const string Property = "jotterSource";
    /// <summary>The Drive property of a transcript file that says what wrote the title in its name. Versions before 1.3.0-Alpha2 ignore it.</summary>
    public const string TitleProperty = "jotterTitled";
    /// <summary>Drive allows 124 bytes for a property's name and value together.</summary>
    const int ValueLimit = 124 - 12;

    /// <summary>What the info window lists after "Local" or "Cloud": "Groq · whisper-large-v3" or "small · GPU".</summary>
    public string Details => string.Join(" · ", (Cloud ? new[] { Provider, Model } : [Model, Provider]).Where(p => p.Length > 0));

    public string Encode() => $"{(Cloud ? "cloud" : Fallback ? "fallback" : "local")}|{Provider.Replace("|", "")}|{Model.Replace("|", "")}{(Edited ? EditedMark : "")}";

    public static TranscriptSource? Decode(string? text) =>
        text?.Split('|') is [var kind, var provider, var model] && kind is "cloud" or "local" or "fallback" && model.Length > 0
            ? model.Length > EditedMark.Length && model.EndsWith(EditedMark, StringComparison.Ordinal)
                ? new(kind == "cloud", provider, model[..^EditedMark.Length], kind == "fallback", Edited: true)
                : new(kind == "cloud", provider, model, kind == "fallback")
            : null;

    /// <summary>The property value: it names the content it describes, so that it does not survive as a claim about another text.</summary>
    public static string ToProperty(string md5, TranscriptSource source)
    {
        string value;
        // A long name of a model is cut, never the mark behind it.
        while (Encoding.UTF8.GetByteCount(value = md5[..8].ToLowerInvariant() + "|" + source.Encode()) > ValueLimit && source.Model.Length > 1)
            source = source with { Model = source.Model[..^(source.Model.Length > 2 && char.IsLowSurrogate(source.Model[^1]) ? 2 : 1)] };
        return value;
    }

    /// <summary>The source a property names for the content with this checksum; null when it is about another content.</summary>
    public static TranscriptSource? FromProperty(string? value, string md5) =>
        value != null && md5.Length >= 8 && value.StartsWith(md5[..8] + "|", StringComparison.OrdinalIgnoreCase) ? Decode(value[9..]) : null;

    /// <summary>
    /// The part of a note's name that survives a new title (date, time and counter), so that two notes with the same text stay
    /// apart. A name without it counts as a whole.
    /// </summary>
    public static string NoteStamp(string name) =>
        Stamp.Match(name) is { Success: true } m ? m.Groups[1].Value + m.Groups[2].Value : name.ToLowerInvariant();

    static readonly Regex Stamp = new(@"^(\d{4}-\d{2}-\d{2} \d{4})h?( \(\d+\))?(?: - .*)?$");

    public static string Key(string name, string md5) => NoteStamp(name) + "|" + md5.ToLowerInvariant();

    /// <summary>The checksum of the title in a note's name; it takes the place of the text's one where a title is meant.</summary>
    public static string TitleDigest(string name) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(NoteNaming.TitleOf(name)))).ToLowerInvariant();

    public static string TitleKey(string name) => Key(name, TitleDigest(name));

    public enum Step { None, Push, Adopt }

    /// <summary>What a sync does for one transcript. News made here goes up; otherwise what Drive says counts.</summary>
    public static Step Decide(TranscriptSource? local, bool dirty, TranscriptSource? remote)
    {
        if (local != null && (dirty || remote == null)) return local == remote && !dirty ? Step.None : Step.Push;
        return remote != null && remote != local ? Step.Adopt : Step.None;
    }
}

/// <summary>Remembers on this PC what made each transcript, or with <paramref name="titles"/> what wrote each title.</summary>
public sealed class TranscriptSources(string? path = null, bool titles = false)
{
    /// <param name="AsMade">The text is known to be exactly what the model wrote (see <see cref="IsAsMade"/>).</param>
    public sealed record Entry(string Source, bool Dirty, bool AsMade = false);

    readonly string path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "transcript-sources.json");
    readonly object gate = new();
    Dictionary<string, Entry>? entries;

    Dictionary<string, Entry> All
    {
        get
        {
            if (entries != null) return entries;
            try { if (File.Exists(path)) entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)); }
            catch (Exception ex) { Log.Error("Reading the transcript sources failed", ex); }
            return entries ??= new();
        }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(entries));
        }
        catch (Exception ex) { Log.Error("Saving the transcript sources failed", ex); }   // only a detail of the info window
    }

    public static string Md5Of(string file) { using var s = File.OpenRead(file); return Convert.ToHexString(MD5.HashData(s)).ToLowerInvariant(); }

    public (TranscriptSource? Source, bool Dirty) Get(string key)
    {
        lock (gate) return All.TryGetValue(key, out var e) ? (TranscriptSource.Decode(e.Source), e.Dirty) : (null, false);
    }

    public void Set(string key, TranscriptSource source, bool dirty, bool asMade = false)
    {
        lock (gate) { All[key] = new(source.Encode(), dirty, asMade); Save(); }
    }

    /// <summary>
    /// Is this text certainly the work of the model alone? The key names the text, so an edit anywhere ends it. False also when
    /// it is not known: transcripts from before this was recorded, unless Drive shows it (<see cref="UploadedAsMade"/>).
    /// </summary>
    public bool IsAsMade(string key)
    {
        lock (gate) return All.TryGetValue(key, out var e) && e.AsMade && TranscriptSource.Decode(e.Source) is { Edited: false };
    }

    /// <summary>How long after it was written a transcript goes to Drive at the latest to count as new there.</summary>
    static readonly TimeSpan FirstUpload = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Drive's word that nobody edited a transcript: its content was last written before the file first came to Drive, and only
    /// shortly before. An edit is written after that. A file that came to Drive again later (another Drive folder) says nothing.
    /// </summary>
    public static bool UploadedAsMade(DriveFile f) => f.Edited is { } written && written <= f.Created && f.Created - written <= FirstUpload;

    /// <summary>The transcript was edited by hand: what made it stays with the new text, and that it was edited.</summary>
    public void Move(string oldKey, string newKey)
    {
        lock (gate)
        {
            if (oldKey == newKey || !All.Remove(oldKey, out var e)) return;
            All[newKey] = new((TranscriptSource.Decode(e.Source) is { } by ? by with { Edited = true } : null)?.Encode() ?? e.Source, Dirty: true);
            Save();
        }
    }

    /// <summary>Shares the sources through Drive. Call after the file sync, with its listing.</summary>
    public async Task SyncAsync(IDriveApi api, IReadOnlyList<DriveFile> listing, CancellationToken ct = default)
    {
        var asMade = new List<string>();
        foreach (var f in listing.Where(f => !f.IsFolder && f.Md5.Length >= 8 && f.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileNameWithoutExtension(f.Name);
            var digest = titles ? TranscriptSource.TitleDigest(name) : f.Md5;
            var key = TranscriptSource.Key(name, digest);
            var (local, dirty) = Get(key);
            var remote = TranscriptSource.FromProperty(titles ? f.Titled : f.Source, digest);
            if (!titles && UploadedAsMade(f) && !IsAsMade(key)) asMade.Add(key);
            switch (TranscriptSource.Decide(local, dirty, remote))
            {
                case TranscriptSource.Step.Push:
                    ct.ThrowIfCancellationRequested();
                    var value = TranscriptSource.ToProperty(digest, local!);
                    if (titles) await api.SetPropertyAsync(f.Id, TranscriptSource.TitleProperty, value, ct);
                    else await api.SetSourceAsync(f.Id, value, ct);
                    Set(key, local!, false, IsAsMade(key));
                    break;
                case TranscriptSource.Step.Adopt: Set(key, remote!, false, IsAsMade(key)); break;
            }
        }
        lock (gate)
        {
            var known = false;
            foreach (var key in asMade)
                if (All.TryGetValue(key, out var e) && TranscriptSource.Decode(e.Source) is { Edited: false }) { All[key] = e with { AsMade = true }; known = true; }
            if (known) Save();
        }
    }
}
