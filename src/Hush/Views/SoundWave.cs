using System;
using System.Windows;
using System.Windows.Media;

namespace Hush.Views;

public sealed class SoundWave : FrameworkElement
{
    private const int Strands = 42;
    private const int Steps = 180;
    private static readonly LinearGradientBrush DefaultPalette = CreateDefaultPalette();
    private Pen[]? _ribbonPens;
    private Pen[]? _meterPens;
    private readonly WaveformSignal _signal = new();
    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(
        nameof(Palette), typeof(LinearGradientBrush), typeof(SoundWave),
        new FrameworkPropertyMetadata(DefaultPalette, FrameworkPropertyMetadataOptions.AffectsRender, PaletteChanged));
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(SoundWave),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public LinearGradientBrush Palette
    {
        get => (LinearGradientBrush)GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    private GradientStopCollection Stops => Palette?.GradientStops is { Count: 3 } stops
        ? stops : DefaultPalette.GradientStops;

    private static void PaletteChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var wave = (SoundWave)sender;
        wave._ribbonPens = null;
        wave._meterPens = null;
    }

    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public void Pulse(double level, double time)
    {
        if (_signal.Pulse(level, time))
            InvalidateVisual();
    }

    public void Reset()
    {
        _signal.Reset();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width < 1 || size.Height < 1)
            return;
        if (Compact)
        {
            DrawMeter(dc, size);
            return;
        }

        dc.PushClip(new RectangleGeometry(new Rect(size), 19, 19));
        DrawRibbon(dc, size);
        dc.Pop();
    }

    private void DrawMeter(DrawingContext dc, Size size)
    {
        var pens = _meterPens ??= CreateMeterPens(Stops);
        const int half = WaveformSignal.HistoryLength - 1;
        double spacing = size.Width / (half * 2 + 1);
        double center = size.Height / 2;
        for (int i = -half; i <= half; i++)
        {
            double distance = Math.Abs(i) / (double)half;
            double level = _signal.IsLive ? _signal.Amplitude(distance) : .30 + .15 * Math.Cos(i * 1.5);
            double radius = .2 + center * .86 * level * (1 - .82 * distance * distance);
            double x = size.Width / 2 + spacing * i;
            dc.DrawLine(pens[i + half], new Point(x, center - radius), new Point(x, center + radius));
        }
    }

    private void DrawRibbon(DrawingContext dc, Size size)
    {
        var pens = _ribbonPens ??= CreateRibbonPens(Stops);
        // Push each syllable out from the crest. Compute the envelopes once for all strands.
        Span<double> first = stackalloc double[Steps + 1];
        Span<double> second = stackalloc double[Steps + 1];
        Span<double> spread = stackalloc double[Steps + 1];
        const double crest = .63;
        for (int j = 0; j <= Steps; j++)
        {
            double x = j / (double)Steps;
            double distance = Math.Abs(x - crest) / (x < crest ? crest : 1 - crest);
            double strength = _signal.IsLive
                ? .035 + .965 * (.35 * _signal.Amplitude(0) + .65 * _signal.Amplitude(distance))
                : 1;
            first[j] = strength * .32 * Math.Exp(-Math.Pow((x - crest) * 3.3, 2));
            second[j] = strength * (.04 + .15 * Math.Exp(-Math.Pow((x - .96) * 4.5, 2)));
            spread[j] = strength * .11;
        }

        for (int i = 0; i < Strands; i++)
        {
            double t = i / (Strands - 1d);
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                for (int j = 0; j <= Steps; j++)
                {
                    double x = j / (double)Steps;
                    double y = .52 + first[j] * Math.Sin(10.5 * x - 2.4 + 2.7 * t + _signal.Phase)
                        + second[j] * Math.Sin(14 * x + .7 - 2 * t + _signal.Phase * .76)
                        + (t - .5) * spread[j];
                    Point point = new(size.Width * x, size.Height * y);
                    if (j == 0)
                        path.BeginFigure(point, false, false);
                    else
                        path.LineTo(point, true, false);
                }
            }
            curve.Freeze();
            dc.DrawGeometry(null, pens[i], curve);
        }
    }

    private static LinearGradientBrush CreateDefaultPalette()
    {
        var palette = new LinearGradientBrush
        {
            GradientStops = {
                new GradientStop(Color.FromRgb(62, 211, 158), 0),
                new GradientStop(Color.FromRgb(103, 242, 191), .5),
                new GradientStop(Color.FromRgb(208, 250, 133), 1)
            }
        };
        palette.Freeze();
        return palette;
    }

    private static Pen[] CreateRibbonPens(GradientStopCollection stops)
    {
        var pens = new Pen[Strands];
        var first = stops[0].Color;
        var middle = stops[1].Color;
        for (int i = 0; i < pens.Length; i++)
        {
            double t = i / (Strands - 1d);
            var crest = AccentTheme.Mix(middle, stops[2].Color, t);
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
                GradientStops = {
                    new GradientStop(first with { A = 0 }, .035),
                    new GradientStop(first with { A = (byte)(64 + 145 * t) }, .38),
                    new GradientStop(crest with { A = (byte)(85 + 156 * t) }, .68),
                    new GradientStop(middle with { A = (byte)(74 + 90 * t) }, 1)
                }
            };
            pens[i] = new Pen(brush, i == Strands - 1 ? 1.9 : .94);
            pens[i].Freeze();
        }
        return pens;
    }

    private static Pen[] CreateMeterPens(GradientStopCollection stops)
    {
        // Sample across the entire meter, not across the width of each thin bar.
        const int half = WaveformSignal.HistoryLength - 1;
        var pens = new Pen[2 * half + 1];
        for (int i = 0; i < pens.Length; i++)
        {
            int segment = i < half ? 0 : 1;
            var color = AccentTheme.Mix(stops[segment].Color, stops[segment + 1].Color, (double)i / half - segment);
            pens[i] = new Pen(new SolidColorBrush(color), 2.5)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pens[i].Freeze();
        }
        return pens;
    }
}

// Store only normalized display levels. At 30 Hz the outer bars trail the center by 400 ms.
internal sealed class WaveformSignal
{
    public const int HistoryLength = 13;
    private readonly double[] _levels = new double[HistoryLength];
    private double _lastTime;
    public bool IsLive { get; private set; }
    public double Phase { get; private set; }

    public bool Pulse(double level, double time)
    {
        if (!double.IsFinite(time))
            return false;
        if (time < _lastTime || time - _lastTime > .5)
            Reset();

        double elapsed = IsLive ? time - _lastTime : 0;
        _lastTime = time;
        level = double.IsFinite(level) ? Math.Clamp(level, 0, 1) : 0;
        if (IsLive && level == 0 && _levels.AsSpan().IndexOfAnyExcept(0d) < 0)
            return false;

        IsLive = true;
        // React immediately to peaks, with a short release to soften gaps between samples.
        double peak = Math.Max(Math.Sqrt(level), _levels[0] * Math.Exp(-elapsed / .074));
        Array.Copy(_levels, 0, _levels, 1, HistoryLength - 1);
        _levels[0] = peak < .01 ? 0 : peak;
        Phase += elapsed * _levels[0] * 12;
        return true;
    }

    public double Amplitude(double distance)
    {
        double position = Math.Clamp(distance, 0, 1) * (HistoryLength - 1);
        int index = (int)position;
        int next = Math.Min(index + 1, HistoryLength - 1);
        return double.Lerp(_levels[index], _levels[next], position - index);
    }

    public void Reset()
    {
        Array.Clear(_levels);
        IsLive = false;
        Phase = _lastTime = 0;
    }
}
