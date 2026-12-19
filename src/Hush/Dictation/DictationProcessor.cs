using System;
using System.Diagnostics;
using System.Threading;
using Hush.Correction;

namespace Hush.Dictation;

internal readonly record struct ProcessedText(string Text, string? Original = null, bool CorrectionUnavailable = false);

// Called on the same worker as speech recognition. Ordinary dictation never needs to load the tagger.
internal sealed class DictationProcessor(string correctionDirectory) : IDisposable
{
    private readonly Lazy<TidyModel> _model = new(() => new TidyModel(correctionDirectory));

    public ProcessedText Process(string raw, Preferences options, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string corrected = raw;
        bool unavailable = false;
        if (options.SelfCorrection && !options.Multilingual && raw.Length <= Transcript.MaxLength)
        {
            try
            {
                corrected = SpokenCorrections.Apply(raw, (words, ct) => _model.Value.Score(words, ct), token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                Trace.TraceWarning("Spoken correction unavailable ({0}: {1:X8}).", ex.GetType().Name, ex.HResult);
                unavailable = true;
            }
        }
        token.ThrowIfCancellationRequested();
        string text = TranscriptFormatter.Format(corrected, options);
        if (corrected != raw && text.Length == 0)
            return new(TranscriptFormatter.Format(raw, options));
        return new(text, corrected == raw ? null : raw, unavailable);
    }

    public void Dispose()
    {
        if (_model.IsValueCreated)
            _model.Value.Dispose();
    }
}
