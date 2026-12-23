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
/// </summary>
public sealed record TranscriptSource(bool Cloud, string Provider, string Model, bool Fallback = false)
{
    /// <summary>The Drive property of a transcript file.</summary>
    public const string Property = "jotterSource";
    /// <summary>Drive allows 124 bytes for a property's name and value together.</summary>
    const int ValueLimit = 124 - 12;

    /// <summary>What the info window lists after "Local" or "Cloud": "Groq · whisper-large-v3" or "small · GPU".</summary>
    public string Details => string.Join(" · ", (Cloud ? new[] { Provider, Model } : [Model, Provider]).Where(p => p.Length > 0));

    public string Encode() => $"{(Cloud ? "cloud" : Fallback ? "fallback" : "local")}|{Provider.Replace("|", "")}|{Model.Replace("|", "")}";

    public static TranscriptSource? Decode(string? text) =>
        text?.Split('|') is [var kind, var provider, var model] && kind is "cloud" or "local" or "fallback" && model.Length > 0
            ? new(kind == "cloud", provider, model, kind == "fallback") : null;

    /// <summary>The property value: it names the content it describes, so that it does not survive as a claim about another text.</summary>
    public static string ToProperty(string md5, TranscriptSource source)
    {
        var value = md5[..8].ToLowerInvariant() + "|" + source.Encode();
        while (Encoding.UTF8.GetByteCount(value) > ValueLimit) value = value[..^(char.IsLowSurrogate(value[^1]) ? 2 : 1)];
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

    public enum Step { None, Push, Adopt }

    /// <summary>What a sync does for one transcript. News made here goes up; otherwise what Drive says counts.</summary>
    public static Step Decide(TranscriptSource? local, bool dirty, TranscriptSource? remote)
    {
        if (local != null && (dirty || remote == null)) return local == remote && !dirty ? Step.None : Step.Push;
        return remote != null && remote != local ? Step.Adopt : Step.None;
    }
}

/// <summary>Remembers on this PC what made each transcript.</summary>
public sealed class TranscriptSources(string? path = null)
{
    public sealed record Entry(string Source, bool Dirty);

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

    public void Set(string key, TranscriptSource source, bool dirty)
    {
        lock (gate) { All[key] = new(source.Encode(), dirty); Save(); }
    }

    /// <summary>The transcript was edited by hand: what made it stays with the new text.</summary>
    public void Move(string oldKey, string newKey)
    {
        lock (gate)
        {
            if (oldKey == newKey || !All.Remove(oldKey, out var e)) return;
            All[newKey] = e with { Dirty = true };
            Save();
        }
    }

    /// <summary>Shares the sources through Drive. Call after the file sync, with its listing.</summary>
    public async Task SyncAsync(IDriveApi api, IReadOnlyList<DriveFile> listing, CancellationToken ct = default)
    {
        foreach (var f in listing.Where(f => !f.IsFolder && f.Md5.Length >= 8 && f.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            var key = TranscriptSource.Key(Path.GetFileNameWithoutExtension(f.Name), f.Md5);
            var (local, dirty) = Get(key);
            var remote = TranscriptSource.FromProperty(f.Source, f.Md5);
            switch (TranscriptSource.Decide(local, dirty, remote))
            {
                case TranscriptSource.Step.Push:
                    ct.ThrowIfCancellationRequested();
                    await api.SetSourceAsync(f.Id, TranscriptSource.ToProperty(f.Md5, local!), ct);
                    Set(key, local!, false);
                    break;
                case TranscriptSource.Step.Adopt: Set(key, remote!, false); break;
            }
        }
    }
}
