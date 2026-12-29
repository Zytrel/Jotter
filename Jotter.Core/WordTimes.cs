using System.Security.Cryptography;
using System.Text;

namespace Jotter.Core;

/// <summary>
/// When the words of a transcript made on this PC were heard: one small file per transcript in the app's own data, found by its
/// text, so it survives renaming. A file holds only numbers (the length of the recording, then the time of each word), no text.
/// A transcript from elsewhere has none.
/// </summary>
public sealed class WordTimes(string folder)
{
    /// <summary>Where the app keeps them.</summary>
    public static string DefaultFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "word-times");

    /// <summary>A recording that is this much shorter or longer was cut (or restored) since: the times do not fit any more.</summary>
    const int SameLengthMs = 500;

    static string[] WordsOf(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    // Line breaks and spaces do not count: a text box or an editor may change them.
    string FileOf(string text) => Path.Combine(folder, Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(string.Join(' ', WordsOf(text))))));

    int[]? Numbers(string text)
    {
        try
        {
            var file = FileOf(text);
            if (!File.Exists(file)) return null;
            var numbers = WordsOf(File.ReadAllText(file)).Select(int.Parse).ToArray();
            return numbers.Length == WordsOf(text).Length + 1 ? numbers : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            Log.Error("Reading the word times failed", ex);
            return null;
        }
    }

    void Save(string text, IReadOnlyList<TimedWord> heard, int lengthMs)
    {
        if (heard.Count == 0 || WordsOf(text) is not { Length: > 0 } words) return;
        try
        {
            Directory.CreateDirectory(folder);
            AtomicFile.WriteAllText(FileOf(text), string.Join(' ', TextFollow.Align(words, heard).Prepend(lengthMs)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Saving the word times failed", ex); }   // the passages are estimated then
    }

    /// <summary>Notes the times of the words the model heard for the transcript made from them.</summary>
    public void Write(string text, IReadOnlyList<TimedWord> heard, double lengthMs) => Save(text, heard, (int)lengthMs);

    /// <summary>The words of a transcript with their times; empty when they are not known for a recording of this length.</summary>
    public List<TimedWord> Read(string text, double lengthMs)
        => Numbers(text) is { } n && Math.Abs(n[0] - lengthMs) <= SameLengthMs ? [.. WordsOf(text).Zip(n.Skip(1), (word, at) => new TimedWord(at, word))] : [];

    /// <summary>The transcript was corrected: the times stay with the new text. The old ones are kept, for a correction that is taken back.</summary>
    public void Move(string before, string after)
    {
        if (Numbers(before) is not { } n || Numbers(after) is { } there && Math.Abs(there[0] - n[0]) <= SameLengthMs) return;
        Save(after, [.. WordsOf(before).Zip(n.Skip(1), (word, at) => new TimedWord(at, word))], n[0]);
    }
}
