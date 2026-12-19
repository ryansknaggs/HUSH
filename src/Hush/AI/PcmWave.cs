using System;
using System.IO;

namespace Hush.AI;

internal static class PcmWave
{
    // The capture buffer is mono at 16 kHz. Five minutes of 16-bit PCM is under 10 MB.
    public static byte[] Encode(float[] samples)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(samples.Length, RecordingFormat.MaxSamples);
        int size = samples.Length * sizeof(short);
        byte[] data = new byte[44 + size];
        using var writer = new BinaryWriter(new MemoryStream(data));
        writer.Write("RIFF"u8);
        writer.Write(36 + size);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(RecordingFormat.SampleRate);
        writer.Write(RecordingFormat.SampleRate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(size);
        foreach (float value in samples)
            writer.Write((short)(Math.Clamp(value, -1f, 1f) * short.MaxValue));
        return data;
    }
}
