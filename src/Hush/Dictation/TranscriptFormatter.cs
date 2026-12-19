using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Hush.Dictation;

internal static partial class TranscriptFormatter
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    // Keep meaningful words like "like" and "well". Only remove clear English hesitations.
    [GeneratedRegex(@"(?:,\s+)?(?<![\w'-])(?:u+m+|u+h+|e+r+m+)(?![\w'-])(?:[,;:]|\.+(?=\s|$))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Hesitations();

    [GeneratedRegex(@"\s+([.,!?;:])")]
    private static partial Regex BeforePunctuation();

    public static string Format(string raw, Preferences preferences)
    {
        var text = Whitespace().Replace(raw, " ").Trim();
        if (preferences.CleanFillers && !preferences.Multilingual)
        {
            bool startsWithFiller = Hesitations().Match(text) is { Success: true, Index: 0 };
            text = Hesitations().Replace(text, match => match.Value.StartsWith(',') ? " " : "");
            text = BeforePunctuation().Replace(Whitespace().Replace(text, " "), "$1").Trim();
            if (startsWithFiller && text.Length > 0)
                text = char.ToUpperInvariant(text[0]) + text[1..];
        }

        if (!text.Any(char.IsLetterOrDigit))
            return "";
        if (preferences.Dictionary.Length == 0)
            return text;

        // One pass over literal phrases so replacements never cascade or expand recursively.
        var phrases = preferences.Dictionary.ToDictionary(r => r.Heard, r => r.Written, StringComparer.OrdinalIgnoreCase);
        var alternatives = string.Join('|', phrases.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape));
        var pattern = new Regex(@"(?<!\w)(?:" + alternatives + @")(?!\w)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        var result = pattern.Replace(text, m => phrases.GetValueOrDefault(m.Value, m.Value));
        if (result.Length > Transcript.MaxLength)
            throw new InvalidOperationException("Dictionary expansions exceeded the text limit.");
        return result;
    }
}
