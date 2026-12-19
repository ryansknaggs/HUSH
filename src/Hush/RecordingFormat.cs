namespace Hush;

/// <summary>Mono floating-point PCM shared by microphone capture and transcription.</summary>
public static class RecordingFormat
{
    public const int SampleRate = 16_000;
    public const int MaxSeconds = 5 * 60;
    public const int MaxSamples = SampleRate * MaxSeconds;
}
