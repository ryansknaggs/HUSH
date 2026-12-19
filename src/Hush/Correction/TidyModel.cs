using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.ML.OnnxRuntime;

namespace Hush.Correction;

// Yapp Tidy predicts word labels. Only deletion probabilities are used, never generated text.
internal sealed class TidyModel : IDisposable
{
    private const int Labels = 16;
    private const int MaxTokens = 384;
    private readonly TidyTokenizer _tokenizer;
    private readonly InferenceSession _session;

    public TidyModel(string directory)
    {
        string Verify(string filename, long length, string hash)
        {
            var path = Path.Combine(directory, filename);
            if (new FileInfo(path).Length != length || ModelIntegrity.Hash(path) != hash)
                throw new InvalidDataException($"Invalid correction model asset: {filename}.");
            return path;
        }

        var tokenizer = Verify("tokenizer.json", 3583228, "6C8AAA9A542084F2457EAB775D4EEB51F92A70C0FD9DE28D5EDB0DDEC3C08D30");
        var model = Verify("tagger.onnx", 164422987, "B10ADEDD1A25E59272575AB5C8A5A60A5DF2F1EF09B2F6418B0191255580C423");
        _tokenizer = new TidyTokenizer(tokenizer);
        using var options = new SessionOptions { IntraOpNumThreads = Math.Min(Environment.ProcessorCount, 4) };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        _session = new InferenceSession(model, options);
    }

    public float[] Score(string[] words, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var (ids, starts) = _tokenizer.Encode(words);
        if (ids.Length > MaxTokens)
            return new float[words.Length];

        long[] shape = [1, ids.Length];
        long[] mask = new long[ids.Length];
        Array.Fill(mask, 1L);
        using var inputIds = OrtValue.CreateTensorValueFromMemory(ids, shape);
        using var attention = OrtValue.CreateTensorValueFromMemory(mask, shape);
        using var run = new RunOptions();
        using var registration = token.Register(() => run.Terminate = true);
        using var output = _session.Run(run, new Dictionary<string, OrtValue>
        {
            ["input_ids"] = inputIds,
            ["attention_mask"] = attention
        }, _session.OutputNames);
        var logits = output.Single().GetTensorDataAsSpan<float>();
        if (logits.Length != ids.Length * Labels)
            throw new InvalidDataException("Unexpected correction tagger output.");

        var scores = new float[words.Length];
        for (int i = 0; i < scores.Length; i++)
        {
            // The first subtoken is supervised. Label zero is DELETE in the pinned model.
            var row = logits.Slice(starts[i] * Labels, Labels);
            double total = 1;
            for (int label = 1; label < Labels; label++)
                total += Math.Exp(row[label] - row[0]);
            scores[i] = (float)(1 / total);
        }
        return scores;
    }

    public void Dispose() => _session.Dispose();
}
