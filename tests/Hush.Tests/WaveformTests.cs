using Hush.Views;
using Xunit;

namespace Hush.Tests;

public sealed class WaveformTests
{
    [Fact]
    public void SilenceDoesNotMoveTheWave()
    {
        var signal = new WaveformSignal();
        Assert.True(signal.Pulse(0, 0));
        Assert.True(signal.IsLive);
        Assert.False(signal.Pulse(0, .033));
        Assert.Equal(0, signal.Amplitude(0));
        Assert.Equal(0, signal.Phase);
    }

    [Fact]
    public void PeaksReachTheCenterImmediatelyAndTravelOutward()
    {
        var signal = new WaveformSignal();
        signal.Pulse(.09, 0);
        double quiet = signal.Amplitude(0);
        signal.Pulse(.81, .033);
        Assert.True(signal.Amplitude(0) > quiet);
        Assert.Equal(quiet, signal.Amplitude(1d / (WaveformSignal.HistoryLength - 1)));
        Assert.Equal(0, signal.Amplitude(1));
        Assert.True(signal.Phase > 0);

        for (int i = 1; i < WaveformSignal.HistoryLength; i++)
            signal.Pulse(0, .033 * (i + 1));
        Assert.True(signal.Amplitude(1) > quiet);
        Assert.True(signal.Amplitude(0) < quiet);

        for (int i = 15; i < 40; i++)
            signal.Pulse(0, .033 * i);
        var phase = signal.Phase;
        Assert.False(signal.Pulse(0, 1.32));
        Assert.Equal(phase, signal.Phase);
        Assert.Equal(0, signal.Amplitude(1));
    }

    [Fact]
    public void ResetAndLongInterruptionsClearPriorActivity()
    {
        var signal = new WaveformSignal();
        signal.Pulse(2, 0);
        Assert.Equal(1, signal.Amplitude(0));
        signal.Pulse(double.NaN, 3);
        Assert.Equal(0, signal.Amplitude(0));
        signal.Pulse(1, 3.05);
        signal.Reset();
        Assert.False(signal.IsLive);
        Assert.Equal(0, signal.Phase);
        Assert.Equal(0, signal.Amplitude(0));
        Assert.Equal(0, signal.Amplitude(1));
    }
}
