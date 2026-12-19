using System;
using System.Threading.Tasks;
using Hush.Audio;
using Xunit;

namespace Hush.Tests;

public sealed class AudioTests
{
    [Fact]
    public void SessionStopsAtTheExactLimitEvenWhenTheLastPacketIsTooLarge()
    {
        var buffer = new SpeechBuffer(3);
        buffer.Append([0.25f, -0.5f]);
        Assert.False(buffer.IsFull);
        buffer.Append([0.125f, 1]);
        Assert.True(buffer.IsFull);
        Assert.Equal(0f, buffer.Append([1]));
        Assert.Equal(new[] { 0.25f, -0.5f, 0.125f }, buffer.ToArray());
    }

    [Fact]
    public void InvalidSamplesCannotPoisonTheMeterOrRecognizer()
    {
        var buffer = new SpeechBuffer(5);
        float level = buffer.Append([float.NaN, float.PositiveInfinity, float.NegativeInfinity, -2, 2]);
        Assert.Equal(1f, level);
        Assert.Equal(new[] { 0f, 0f, 0f, -1f, 1f }, buffer.ToArray());
    }

    [Fact]
    public void MeterFollowsSpeechAndDoesNotBoostAudio()
    {
        var buffer = new SpeechBuffer(8);
        Assert.Equal(0f, buffer.Append([]));
        Assert.Equal(0f, buffer.Append([0, 0]));
        float quiet = buffer.Append([0.01f, -0.01f]);
        float loud = buffer.Append([0.1f, -0.1f]);
        Assert.True(0 < quiet && quiet < loud && loud < 1);
        Assert.Equal(new[] { 0f, 0f, 0.01f, -0.01f, 0.1f, -0.1f }, buffer.ToArray());
    }

    [Fact]
    public async Task CannotStopBeforeStartOrReopenDisposedSession()
    {
        using var mic = new Microphone();
        await Assert.ThrowsAsync<InvalidOperationException>(mic.StopAsync);
        mic.Dispose();
        Assert.Throws<ObjectDisposedException>(() => mic.Start(""));
        await Assert.ThrowsAsync<ObjectDisposedException>(mic.StopAsync);
    }
}
