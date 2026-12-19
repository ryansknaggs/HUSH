using System;
using System.IO;
using Hush.Correction;
using Xunit;

namespace Hush.Tests;

public sealed class TidyTokenizerTests
{
    private static readonly string TokenizerPath = Path.Combine(AppContext.BaseDirectory, "correction", "tokenizer.json");
    private static readonly Lazy<TidyTokenizer> Tokenizer = new(() => new TidyTokenizer(TokenizerPath));

    [TokenizerFact]
    public void MatchesReferenceWordBoundariesAndTokens()
    {
        // Hugging Face tokenizers 0.22.2, encode(words, is_pretokenized=True).
        Check("Let's meet Tuesday, actually, make that Wednesday.",
            [50281, 1466, 434, 49422, 28266, 13, 35264, 13, 11145, 3529, 28781, 15, 50282],
            [1, 3, 4, 6, 8, 9, 10]);
        Check("I'll be there at 3:30, no wait, 4:15!",
            [50281, 42, 1833, 1257, 9088, 255, 20, 27, 1229, 13, 2369, 14061, 13, 21, 27, 1010, 2, 50282],
            [1, 3, 4, 5, 6, 10, 11, 13]);
        Check("Cafe\u0301, naïve — 日本語 😀",
            [50281, 36, 2320, 860, 13, 2072, 30180, 1128, 49868, 19119, 241, 14931, 235, 211, 50282],
            [1, 5, 7, 8, 11]);
        Check("[CLS] [SEP] [MASK]. test[MASK]test #hello",
            [50281, 50281, 50282, 50284, 15, 2566, 50284, 2566, 4, 25521, 50282],
            [1, 2, 3, 5, 8]);
        Check("", [50281, 50282], []);
    }

    [TokenizerFact]
    public void RejectsMalformedOrExcessiveInputs()
    {
        var tokenizer = Tokenizer.Value;
        Assert.Throws<ArgumentException>(() => tokenizer.Encode([""]));
        Assert.Throws<ArgumentException>(() => tokenizer.Encode(["two words"]));
        Assert.Throws<ArgumentException>(() => tokenizer.Encode([new string('a', TidyTokenizer.MaxWordLength + 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => tokenizer.Encode(new string[TidyTokenizer.MaxWords + 1]));
    }

    private static void Check(string input, long[] expectedIds, int[] expectedStarts)
    {
        var encoded = Tokenizer.Value.Encode(input.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(expectedIds, encoded.Ids);
        Assert.Equal(expectedStarts, encoded.WordStarts);
    }

    private sealed class TokenizerFactAttribute : FactAttribute
    {
        public TokenizerFactAttribute()
        {
            if (!File.Exists(TokenizerPath))
                Skip = "The Yapp Tidy tokenizer is not installed.";
        }
    }
}
