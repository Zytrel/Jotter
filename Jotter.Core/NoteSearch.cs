using System.Globalization;

namespace Jotter.Core;

/// <summary>Search filter for the note list: matches the note name (date, time, title) and the transcript text.</summary>
public static class NoteSearch
{
    static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
    // Case and accents do not matter: "akte" finds "Akte", "munze" finds "Münze".
    const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;

    /// <summary>The words of a search query; empty when there is nothing to filter by.</summary>
    public static string[] Terms(string? query) =>
        string.IsNullOrWhiteSpace(query) ? [] : query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>True when every term is found in the name or in the transcript (each term may match either).</summary>
    /// <param name="transcript">Read only when a term is not in the name, so a missing or slow transcript costs nothing for name hits.</param>
    public static bool Matches(string name, Func<string?> transcript, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0) return true;
        string? text = null; bool loaded = false;
        foreach (var term in terms)
        {
            if (Contains(name, term)) continue;
            if (!loaded) { text = transcript(); loaded = true; }
            if (text == null || !Contains(text, term)) return false;
        }
        return true;
    }

    public static bool Matches(string name, string? transcript, IReadOnlyList<string> terms) => Matches(name, () => transcript, terms);

    static bool Contains(string text, string term) => Compare.IndexOf(text, term, Options) >= 0;
}
