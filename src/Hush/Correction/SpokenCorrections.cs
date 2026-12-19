using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Hush.Correction;

internal static class SpokenCorrections
{
    private const int MaxRemoval = 16;
    private const int Context = 24;
    private const int BlockSize = TidyTokenizer.MaxWords - 2 * Context;
    private const float MinimumDeleteScore = .97f;
    private const float MaximumKeepScore = .10f;

    public static string Apply(string text, Func<string[], CancellationToken, float[]> score, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is < 3 or > 1536 || words.Any(w => w.Length > TidyTokenizer.MaxWordLength))
            return text;

        var terms = Array.ConvertAll(words, w => w.Trim(' ', ',', '.', '?', '!', ':', ';', '-', '–', '—')
            .Replace('’', '\'').ToLowerInvariant());
        bool[] removed = new bool[words.Length];

        // A repair belongs to the block containing its last cue word. Score overlapping
        // context so a block boundary can never split a deletion into two decisions.
        for (int block = 0; block < words.Length; block += BlockSize)
        {
            int limit = Math.Min(words.Length - 1, block + BlockSize);
            int left = Math.Max(0, block - Context);
            int right = Math.Min(words.Length, limit + Context);
            float[]? scores = null;
            for (int end = Math.Max(2, block + 1); end <= limit; end++)
            {
                if (CueLength(terms, end) == 0)
                    continue;
                token.ThrowIfCancellationRequested();
                if (scores == null)
                {
                    scores = score(words[left..right], token);
                    if (scores.Length != right - left || scores.Any(s => !float.IsFinite(s) || s < 0 || s > 1))
                        throw new InvalidDataException("Invalid correction scores.");
                }

                int count = RemovalLength(scores, end - left);
                if (count > 0 && IsSafeRepair(terms, end - count, end, scores.AsSpan(end - left)))
                    Array.Fill(removed, true, end - count, count);
            }
        }

        if (!removed.Contains(true))
            return text;
        int prior = -1;
        for (int i = 0; i < words.Length; i++)
        {
            if (removed[i])
                continue;
            if (i > prior + 1 && (prior < 0 || words[prior][^1] is '.' or '!' or '?'))
                words[i] = char.ToUpperInvariant(words[i][0]) + words[i][1..];
            prior = i;
        }
        return string.Join(" ", words.Where((_, index) => !removed[index]));
    }

    // A doubtful word on either boundary can turn a correct deletion into a partial one.
    private static int RemovalLength(float[] scores, int end)
    {
        if (scores[end] > MaximumKeepScore)
            return 0;
        int start = end;
        while (start > 0 && scores[start - 1] >= MinimumDeleteScore)
            start--;
        if (start > 0 && scores[start - 1] > MaximumKeepScore)
            return 0;
        return end - start is >= 2 and <= MaxRemoval ? end - start : 0;
    }

    private static int CueLength(string[] terms, int end)
    {
        if (end >= 2 && (terms[end - 2], terms[end - 1]) is
            ("make" or "scratch" or "strike", "that") or ("i", "mean" or "meant") or ("no", "wait")
            or ("wait", "no") or ("make", "it"))
            return 2;
        return end > 0 && terms[end - 1] is "actually" or "sorry" or "no" or "correction" or "rather" ? 1 : 0;
    }

    private static bool StartsClause(string term) => term is "i" or "we" or "let's" or "you" or "they" or "he" or "she";

    private static bool IsSafeRepair(string[] terms, int start, int end, ReadOnlySpan<float> retainedScores)
    {
        int cue = end;
        while (cue > start && CueLength(terms, cue) is > 0 and var length)
            cue -= length;
        if (cue <= start)
            return false;

        // "Let's meet Tuesday, I mean let's meet Wednesday" repeats the opening.
        // A new clause alone is insufficient. Require an explicit cue and a confident
        // repetition of every word before the one being replaced.
        if (StartsClause(terms[end]))
        {
            int prefix = cue - start - 1;
            if (CueLength(terms, end) != 2 || prefix < 2 || prefix >= retainedScores.Length
                || !terms.AsSpan(start, prefix).SequenceEqual(terms.AsSpan(end, prefix))
                || retainedScores[..(prefix + 1)].ContainsAnyExceptInRange(0f, MaximumKeepScore))
                return false;

            start += prefix;
            end += prefix;
            if (terms[start] == terms[end] || terms[end] is "again" or "too"
                || (end + 1 < terms.Length && terms[end + 1] is "too" or "also" or "as"))
                return false;
        }

        if (!terms[end].Any(char.IsLetterOrDigit) || CueLength(terms, end + 1) != 0
            || (end + 2 <= terms.Length && CueLength(terms, end + 2) == 2))
            return false;

        // An addition or qualification is easy for the tagger to misread as a replacement.
        if (terms[end] is "and" or "or" or "but" or "if" or "because" or "when" or "with" or "also" or "please"
            || StartsClause(terms[end])
            || (terms[end] is "at" or "in" or "on" or "to" or "for" or "by" && terms[start] != terms[end]))
            return false;

        for (int i = start; i <= end; i++)
        {
            if (terms[i] is "not" or "never" or "without" || terms[i].EndsWith("n't", StringComparison.Ordinal)
                || terms[i].IndexOfAny(['"', '“', '”']) >= 0)
                return false;
        }

        // Preserve the unit in ambiguous repairs such as "five apples, make that six".
        string unit = terms[cue - 1];
        if (IsNumber(terms[end]) && !IsNumber(unit) && unit is not ("am" or "pm" or "a.m" or "p.m"))
        {
            if (start > 0 && IsNumber(terms[start - 1]))
                return false;
            if (IsNumber(terms[start]) && (end + 1 == terms.Length || terms[end + 1] != unit))
                return false;
        }
        return true;
    }

    private static bool IsNumber(string word) => word.Any(char.IsDigit) ||
        word is "one" or "two" or "three" or "four" or "five" or "six" or "seven" or "eight" or "nine" or "ten";
}
