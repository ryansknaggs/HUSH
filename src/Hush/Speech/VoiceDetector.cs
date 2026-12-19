using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using SherpaOnnx;

namespace Hush.Speech;

// The managed VAD wrapper treats a failed native load just like a silent recording.
// Use the same C API and managed config, checking the detector handle at startup.
internal sealed class VoiceDetector : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string Library = "sherpa-onnx-c-api";
    private const int FrameSize = 512;

    public VoiceDetector(string modelPath) : base(ownsHandle: true)
    {
        var config = new VadModelConfig();
        config.SampleRate = RecordingFormat.SampleRate;
        config.SileroVad.Model = modelPath;
        config.SileroVad.WindowSize = FrameSize;
        config.SileroVad.Threshold = 0.45f;
        config.SileroVad.MinSpeechDuration = 0.12f;
        config.SileroVad.MinSilenceDuration = 0.4f;
        config.SileroVad.MaxSpeechDuration = SpeechEngine.ChunkSeconds;

        SetHandle(SherpaOnnxCreateVoiceActivityDetector(ref config, SpeechEngine.ChunkSeconds + 1));
        if (IsInvalid)
            throw new InvalidOperationException("Unable to start the local Silero voice detector.");
    }

    public ReadOnlySpan<float> TrimSilence(ReadOnlySpan<float> samples, CancellationToken token)
    {
        // Preserve natural pauses and give the decoder context on both sides of speech.
        // The extra frame drains the final partial window even on an abrupt hotkey stop.
        const int padding = RecordingFormat.SampleRate / 3;
        int first = -1, last = 0;
        var frame = new float[FrameSize];
        try
        {
            for (int i = 0; i < samples.Length + FrameSize; i += FrameSize)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Clamp(samples.Length - i, 0, FrameSize);
                if (count > 0)
                    samples.Slice(i, count).CopyTo(frame);
                frame.AsSpan(count).Clear();
                SherpaOnnxVoiceActivityDetectorAcceptWaveform(this, frame, FrameSize);
                if (SherpaOnnxVoiceActivityDetectorDetected(this) == 0)
                    continue;

                if (first < 0)
                    first = Math.Max(0, i - padding);
                last = Math.Min(samples.Length, i + FrameSize + padding);
            }

            return first < 0 ? [] : samples[first..last];
        }
        finally
        {
            SherpaOnnxVoiceActivityDetectorReset(this);
        }
    }

    protected override bool ReleaseHandle()
    {
        SherpaOnnxDestroyVoiceActivityDetector(handle);
        return true;
    }

    [DllImport(Library)]
    private static extern IntPtr SherpaOnnxCreateVoiceActivityDetector(ref VadModelConfig config, float bufferSizeInSeconds);

    [DllImport(Library)]
    private static extern void SherpaOnnxDestroyVoiceActivityDetector(IntPtr detector);

    [DllImport(Library)]
    private static extern void SherpaOnnxVoiceActivityDetectorAcceptWaveform(VoiceDetector detector, float[] samples, int count);

    [DllImport(Library)]
    private static extern int SherpaOnnxVoiceActivityDetectorDetected(VoiceDetector detector);

    [DllImport(Library)]
    private static extern void SherpaOnnxVoiceActivityDetectorReset(VoiceDetector detector);
}
