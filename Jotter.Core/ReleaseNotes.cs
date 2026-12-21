using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>One section of RELEASENOTES.md (or its German twin RELEASENOTES.de.md): a version (or "Unreleased"), its date if given, and its entries.</summary>
public sealed record ReleaseEntry(string Version, string? Date, IReadOnlyList<string> Items)
{
    public bool IsUnreleased => Version.Equals("Unreleased", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads the small subset of Markdown that RELEASENOTES.md uses: "## 1.2.3 (2026-12-20)" starts a release, "- text" is an entry.
/// Everything else (the title, intro lines, blank lines) is skipped. Same rules as the Android app's ReleaseNotes.
/// </summary>
public static partial class ReleaseNotes
{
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

    public static IReadOnlyList<ReleaseEntry> Parse(string markdown)
    {
        var releases = new List<ReleaseEntry>();
        string? version = null, date = null;
        var items = new List<string>();
        void Flush()
        {
            if (version != null && items.Count > 0) releases.Add(new ReleaseEntry(version, date, items));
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
                items = [];
            }
            else if (version == null) continue;
            else if (line.StartsWith("- ") || line.StartsWith("* ")) items.Add(line[2..].Trim());
            // A wrapped entry continues on an indented line.
            else if (items.Count > 0 && raw.StartsWith("  ") && line.Trim().Length > 0) items[^1] += " " + line.Trim();
        }
        Flush();
        return releases;
    }
}
