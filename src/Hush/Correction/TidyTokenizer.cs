using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hush.Correction;

// Byte-level BPE for the pinned Yapp Tidy tokenizer. Its classifier reads the first
// token of each pre-split word, with no leading space between words.
internal sealed partial class TidyTokenizer
{
    public const int MaxWords = 128;
    public const int MaxWordLength = 100;
    private readonly int[] _byteIds = new int[256];
    private readonly Dictionary<(int Left, int Right), (int Rank, int Id)> _merges;
    private readonly Dictionary<string, int> _added;
    private readonly Regex _addedParts;

    [GeneratedRegex(@"'(?:s|t|re|ve|m|ll|d)|\p{L}+|\p{N}+|[^\p{L}\p{N}\s]+")]
    private static partial Regex WordParts();

    public TidyTokenizer(string tokenizerPath)
    {
        using var stream = File.OpenRead(tokenizerPath);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var model = root.GetProperty("model");
        var vocab = model.GetProperty("vocab").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetInt32(), StringComparer.Ordinal);

        // ByteLevel maps nonprintable bytes to successive code points above Latin-1.
        int next = 256;
        for (int b = 0; b < _byteIds.Length; b++)
        {
            bool printable = b is >= 33 and <= 126 or >= 161 and <= 172 or >= 174;
            // These bytes never occur in UTF-8 and are omitted from this vocabulary.
            if (b is 0xC0 or 0xC1 or >= 0xF5)
                continue;
            _byteIds[b] = vocab[((char)(printable ? b : next++)).ToString()];
        }

        var merges = model.GetProperty("merges");
        _merges = new(merges.GetArrayLength());
        foreach (var pair in merges.EnumerateArray())
        {
            string left = pair[0].GetString()!;
            string right = pair[1].GetString()!;
            _merges.Add((vocab[left], vocab[right]), (_merges.Count, vocab[left + right]));
        }
        _added = root.GetProperty("added_tokens").EnumerateArray()
            .Where(t => !string.IsNullOrWhiteSpace(t.GetProperty("content").GetString()))
            .ToDictionary(t => t.GetProperty("content").GetString()!, t => t.GetProperty("id").GetInt32());
        _addedParts = new Regex("(" + string.Join("|", _added.Keys.Select(Regex.Escape)) + ")");
    }

    public (long[] Ids, int[] WordStarts) Encode(string[] words)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(words.Length, MaxWords);
        var ids = new List<long>(words.Length * 2 + 2) { _added["[CLS]"] };
        var starts = new int[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            string word = words[i];
            if (word is not { Length: > 0 and <= MaxWordLength } || word.Any(char.IsWhiteSpace))
                throw new ArgumentException("Expected a bounded, whitespace-free word.", nameof(words));
            starts[i] = ids.Count;
            foreach (var part in _addedParts.Split(word.Normalize()))
            {
                if (_added.TryGetValue(part, out int special))
                    ids.Add(special);
                else
                    foreach (var match in WordParts().EnumerateMatches(part))
                        EncodePart(part.AsSpan(match.Index, match.Length), ids);
            }
        }
        ids.Add(_added["[SEP]"]);
        return (ids.ToArray(), starts);
    }

    private void EncodePart(ReadOnlySpan<char> part, List<long> ids)
    {
        Span<byte> bytes = stackalloc byte[Encoding.UTF8.GetByteCount(part)];
        Encoding.UTF8.GetBytes(part, bytes);
        Span<int> tokens = stackalloc int[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
            tokens[i] = _byteIds[bytes[i]];

        // Word length is bounded. Merge the leftmost best-ranked pair each pass.
        while (tokens.Length > 1)
        {
            int bestRank = int.MaxValue, index = -1, merged = 0;
            for (int i = 0; i < tokens.Length - 1; i++)
            {
                if (_merges.TryGetValue((tokens[i], tokens[i + 1]), out var pair) && pair.Rank < bestRank)
                {
                    bestRank = pair.Rank;
                    index = i;
                    merged = pair.Id;
                }
            }
            if (index < 0)
                break;
            tokens[index] = merged;
            tokens[(index + 2)..].CopyTo(tokens[(index + 1)..]);
            tokens = tokens[..^1];
        }
        foreach (int id in tokens)
            ids.Add(id);
    }
}
