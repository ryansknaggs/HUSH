using System;
using System.Collections.Generic;
using System.Threading;
using SherpaOnnx;

namespace Hush.Speech;

/// <summary>One local model instance. The caller serializes transcription and disposal.</summary>
public sealed class SpeechEngine : IDisposable
{
    private readonly VoiceDetector _detector;
    private readonly OfflineRecognizer _recognizer;
    private bool _disposed;

    public SpeechEngine(string modelDirectory)
    {
        var files = ModelFiles.Verify(modelDirectory);
        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Transducer.Encoder = files.Encoder;
        config.ModelConfig.Transducer.Decoder = files.Decoder;
        config.ModelConfig.Transducer.Joiner = files.Joiner;
        config.ModelConfig.Tokens = files.Tokens;
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.NumThreads = Math.Min(6, Environment.ProcessorCount);

        _detector = new VoiceDetector(files.Detector);
        try
        {
            _recognizer = new OfflineRecognizer(config);
            // sherpa-onnx reports native initialization failure through a null stream.
            using var probe = CreateStream();
        }
        catch
        {
            _recognizer?.Dispose();
            _detector.Dispose();
            throw;
        }
    }

    public string Transcribe(float[] samples, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(samples.Length, RecordingFormat.MaxSamples);
        cancellationToken.ThrowIfCancellationRequested();

        var parts = new List<string>();
        ReadOnlySpan<float> remaining = samples;
        while (!remaining.IsEmpty)
        {
            int length = NextChunkLength(remaining);
            var chunk = remaining[..length].ToArray();
            remaining = remaining[length..];
            NormalizeGain(chunk);
            var speech = _detector.TrimSilence(chunk, cancellationToken);
            if (speech.IsEmpty)
                continue;

            cancellationToken.ThrowIfCancellationRequested();
            using var stream = CreateStream();
            stream.AcceptWaveform(RecordingFormat.SampleRate, speech.Length == chunk.Length ? chunk : speech.ToArray());
            _recognizer.Decode(stream);
            cancellationToken.ThrowIfCancellationRequested();
            string text = stream.Result.Text.Trim();
            if (text.Length > 0)
                parts.Add(text);
        }

        return string.Join(" ", parts);
    }

    private OfflineStream CreateStream()
    {
        var stream = _recognizer.CreateStream();
        if (stream.Handle != IntPtr.Zero)
            return stream;

        stream.Dispose();
        throw new InvalidOperationException("Unable to start the local Parakeet speech recognizer.");
    }

    // Quiet recordings degrade the NeMo feature extractor. Limit gain so that
    // tiny amounts of background noise aren't amplified to full volume.
    internal static void NormalizeGain(Span<float> samples)
    {
        float peak = 0;
        foreach (float value in samples)
            peak = Math.Max(peak, Math.Abs(value));
        if (!float.IsFinite(peak))
            throw new ArgumentException("Invalid microphone samples.", nameof(samples));
        if (peak == 0 || peak >= 0.5f)
            return;

        float gain = Math.Min(32f, 0.5f / peak);
        for (int i = 0; i < samples.Length; i++)
            samples[i] *= gain;
    }

    // Parakeet recommends 15–20 s chunks. Cut near a natural pause in the
    // last five seconds, leaving at least a second for the next utterance.
    internal const int ChunkSeconds = 20;

    internal static int NextChunkLength(ReadOnlySpan<float> samples)
    {
        const int rate = RecordingFormat.SampleRate;
        const int maximum = ChunkSeconds * rate;
        const int window = rate / 10;
        if (samples.Length <= maximum)
            return samples.Length;

        int limit = Math.Min(maximum, samples.Length - rate);
        int split = limit;
        double lowest = double.PositiveInfinity;
        for (int end = limit; end > maximum - 5 * rate; end -= window / 2)
        {
            double energy = 0;
            foreach (float value in samples[(end - window)..end])
                energy += value * value;
            if (energy < lowest)
            {
                lowest = energy;
                split = end - window / 2;
            }
        }
        return split;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _recognizer.Dispose();
        _detector.Dispose();
    }
}
