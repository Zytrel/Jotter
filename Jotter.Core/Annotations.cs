using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// Whisper writes sounds instead of speech as annotations: "[BLANK_AUDIO]", "[Musik]", "(Lachen)", "*music*". When it was
/// unsure, the marker for unclear words lands inside them ("[(\"Musik\"?)]"). They are not part of the note: removed before the
/// no-speech check, so a recording of only noise counts as silent instead of being titled "[]".
/// </summary>
public static class Annotations
{
    // Square brackets never hold speech; round ones only as an unclear mark ("word"?), which may itself sit in an annotation.
    static readonly Regex Bracketed = new(@"\[[^\[\]]*\]", RegexOptions.Compiled);
    static readonly Regex Parenthesized = new(@"\(\s*(?:[\p{L} ]+|\([""„“][^""„“”]*[""“”]\?\))\s*\)", RegexOptions.Compiled);
    static readonly Regex Starred = new(@"\*[\p{L} ]+\*|♪+", RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    public static string Strip(string text)
    {
        var s = Bracketed.Replace(text, " ");
        s = Parenthesized.Replace(s, " ");
        s = Starred.Replace(s, " ");
        return Spaces.Replace(s, " ").Trim();
    }

    /// <summary>True when the text holds no words: fewer than three letters once the annotations are gone.</summary>
    public static bool IsNoSpeech(string text) => Strip(text).Count(char.IsLetter) < 3;
}
