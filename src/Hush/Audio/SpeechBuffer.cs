using System;
using System.Buffers;

namespace Hush.Audio;

internal sealed class SpeechBuffer(int capacity)
{
    private readonly ArrayBufferWriter<float> _samples = new();

    public bool IsFull => _samples.WrittenCount == capacity;

    public float Append(ReadOnlySpan<float> packet)
    {
        int count = Math.Min(packet.Length, capacity - _samples.WrittenCount);
        if (count == 0)
            return 0;

        var destination = _samples.GetSpan(count);
        double energy = 0;
        for (int i = 0; i < count; i++)
        {
            float sample = float.IsFinite(packet[i]) ? Math.Clamp(packet[i], -1f, 1f) : 0;
            destination[i] = sample;
            energy += sample * sample;
        }
        _samples.Advance(count);

        // Map speech from -55 to -10 dBFS onto the meter without altering the recorded level.
        double decibels = 10 * Math.Log10(energy / count);
        return (float)Math.Clamp((decibels + 55) / 45, 0, 1);
    }

    public float[] ToArray() => _samples.WrittenSpan.ToArray();
}
