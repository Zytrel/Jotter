using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>A group of entries under one "### " heading, such as "New" or "Fixed". <see cref="Title"/> is null for entries without one.</summary>
public sealed record ReleaseGroup(string? Title, IReadOnlyList<string> Items);

/// <summary>One section of RELEASENOTES.md (or its German twin RELEASENOTES.de.md): a version (or "Unreleased"), its date if given, and its entries.</summary>
public sealed record ReleaseEntry(string Version, string? Date, IReadOnlyList<ReleaseGroup> Groups)
{
    /// <summary>All entries, in the order of the file.</summary>
    public IReadOnlyList<string> Items => [.. Groups.SelectMany(g => g.Items)];

    public bool IsUnreleased => Version.Equals("Unreleased", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads the small subset of Markdown that RELEASENOTES.md uses: "## 1.2.3 (2026-12-20)" starts a release, "### New" a group inside it,
/// "- text" is an entry.
/// Everything else (the title, intro lines, blank lines) is skipped. Same rules as the Android app's ReleaseNotes.
/// </summary>
public static partial class ReleaseNotes
{
    /// <summary>The general order of the platforms, also in the files themselves and in the description of a release.</summary>
    public const int Windows = 0, Linux = 1, Android = 2, Watch = 3;

    [GeneratedRegex(@"^##\s+(.+?)(?:\s+\((\d{4}-\d{2}-\d{2})\))?\s*$")]
    private static partial Regex Heading();

    /// <summary>
    /// The release notes that were built into this assembly: the repository's RELEASENOTES.md, or RELEASENOTES.de.md for
    /// <paramref name="language"/> "de". Empty when they are missing.
    /// </summary>
    public static IReadOnlyList<ReleaseEntry> Load(string language = "en")
    {
        var assembly = typeof(ReleaseNotes).Assembly;
        using var stream = (language == "de" ? assembly.GetManifestResourceStream("Jotter.RELEASENOTES.de.md") : null)
            ?? assembly.GetManifestResourceStream("Jotter.RELEASENOTES.md");
        if (stream == null) return [];
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>
    /// The platforms an entry starts with, as "Windows and Android: …" or "Uhr: …", by their place in the general order
    /// (<see cref="Windows"/>, <see cref="Linux"/>, <see cref="Android"/>, <see cref="Watch"/>).
    /// Empty when it starts with none, which means it is about all of them.
    /// </summary>
    public static IReadOnlyList<int> Platforms(string item)
    {
        var colon = item.IndexOf(':');
        if (colon < 0) return [];
        var found = new List<int>();
        foreach (var name in item[..colon].Split([",", " and ", " und "], StringSplitOptions.TrimEntries))
        {
            var platform = name switch { "Windows" => Windows, "Linux" => Linux, "Android" => Android, "Watch" or "Uhr" or "Wear OS" => Watch, _ => -1 };
            if (platform < 0) return [];
            found.Add(platform);
        }
        return found;
    }

    /// <summary>
    /// The entries of a group as an app lists them: those for all platforms, then its own, then the others in the general order. An
    /// entry for several platforms stands with the first of them in this order. Groups without a heading keep the order of the file.
    /// </summary>
    public static IReadOnlyList<string> ForApp(ReleaseGroup group, int own) =>
        group.Title == null ? group.Items : [.. group.Items.OrderBy(i => Platforms(i) is { Count: > 0 } p ? p.Min(x => x == own ? -1 : x) : -2)];

    public static IReadOnlyList<ReleaseEntry> Parse(string markdown)
    {
        var releases = new List<ReleaseEntry>();
        string? version = null, date = null;
        var groups = new List<ReleaseGroup>();
        string? title = null;
        var items = new List<string>();
        void FlushGroup()
        {
            if (items.Count > 0) groups.Add(new ReleaseGroup(title, items));
            items = [];
        }
        void Flush()
        {
            FlushGroup();
            if (version != null && groups.Count > 0) releases.Add(new ReleaseEntry(version, date, groups));
            groups = [];
            title = null;
        }
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd();
            var match = Heading().Match(line);
            if (match.Success)
            {
                Flush();
                version = match.Groups[1].Value.Trim();
                date = match.Groups[2].Success ? match.Groups[2].Value : null;
            }
            else if (version == null) continue;
            else if (line.StartsWith("### "))
            {
                FlushGroup();
                title = line[4..].Trim();
            }
            else if (line.StartsWith("- ") || line.StartsWith("* ")) items.Add(line[2..].Trim());
            // A wrapped entry continues on an indented line.
            else if (items.Count > 0 && raw.StartsWith("  ") && line.Trim().Length > 0) items[^1] += " " + line.Trim();
        }
        Flush();
        return releases;
    }
}
