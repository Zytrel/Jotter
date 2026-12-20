using System.Text.RegularExpressions;

namespace Jotter.Core;

public interface ITitleGenerator { string Generate(string transcript); }

public interface IAsyncTitleGenerator : ITitleGenerator { Task<string> GenerateAsync(string transcript, CancellationToken ct = default); }

/// <summary>Local, rule-based titles (no cloud service): the first meaningful phrase of the transcript, shortened.</summary>
public class HeuristicTitleGenerator : ITitleGenerator
{
    // Leading filler words (English and German) that are skipped.
    static readonly HashSet<string> Fill = new(StringComparer.OrdinalIgnoreCase)
    {
        "so","okay","ok","well","um","uh","yeah","yes","hi","hello","hey","note","and","then","just","i","need","to","have","remember",
        "also","ähm","äh","ja","genau","dann","und","ich","muss","noch","mal","eben","halt","hallo","notiz"
    };

    public string Generate(string transcript)
    {
        var text = Regex.Replace(transcript, @"\s+", " ").Trim();
        if (text.Length == 0) return "Note";
        var sentence = Regex.Split(text, @"(?<=[.!?])\s+")[0];
        var words = sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 3 && Fill.Contains(words[0].Trim(',', '.', '!', '?'))) words.RemoveAt(0);
        var title = string.Join(' ', words.Take(7)).Trim(',', '.', '!', '?', ';', ':', ' ');
        if (!title.Any(char.IsLetterOrDigit)) return "Note";   // only punctuation or brackets left: no usable title
        return char.ToUpper(title[0]) + title[1..];
    }
}
