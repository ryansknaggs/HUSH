using System;
using System.Windows;
using System.Windows.Media;
using Hush.Dictation;

namespace Hush.Views;

internal static class AccentTheme
{
    internal static readonly (string Name, int Rgb)[] Presets =
    [
        ("Hush green", Preferences.DefaultAccent), ("Mint", 0x56E5C0), ("Sky blue", 0x60BEFF),
        ("Violet", 0xB084FF), ("Rose", 0xFF83B8), ("Coral", 0xFF886E), ("Amber", 0xFFCA58)
    ];

    internal static Color FromRgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    internal static bool IsDark(AppearanceMode mode, bool windowsDark) =>
        mode == AppearanceMode.System ? windowsDark : mode == AppearanceMode.Dark;

    // The picker keeps the exact RGB value. Derive dark surfaces and bright highlights
    // separately so even black, white and saturated custom colors keep text readable.
    public static void Apply(ResourceDictionary resources, int rgb, bool dark = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rgb);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rgb, 0xFFFFFF);
        var seed = FromRgb(rgb);
        bool original = rgb == Preferences.DefaultAccent;
        var baseColor = original ? FromRgb(0x169975) : seed;
        var high = Math.Max(baseColor.R, Math.Max(baseColor.G, baseColor.B));
        var low = Math.Min(baseColor.R, Math.Min(baseColor.G, baseColor.B));
        byte Tone(byte channel) => (byte)(255 * (channel - low) / Math.Max(64, high - low));
        var tone = Color.FromRgb(Tone(baseColor.R), Tone(baseColor.G), Tone(baseColor.B));
        var start = original ? FromRgb(0x102E29) : Mix(FromRgb(0x1B1C24), tone, .085);
        var middle = original ? FromRgb(0x0E3C32) : Mix(FromRgb(0x21212F), tone, .16);
        var edge = original ? FromRgb(0x145744) : Mix(FromRgb(0x302F3C), tone, .25);
        var strong = original ? FromRgb(0x13604C) : Mix(FromRgb(0x282836), tone, .26);
        var accent = seed;
        while (Luminance(accent) < .45)
            accent = Mix(accent, Colors.White, .15);
        var related = Mix(tone, Color.FromRgb(tone.B, tone.R, tone.G), .28);
        var waveStart = original ? FromRgb(0x3ED39E) : Mix(related, Colors.White, .4);
        var waveMiddle = original ? FromRgb(0x67F2BF) : Mix(accent, Colors.White, .42);

        void Set(string key, Brush brush)
        {
            brush.Freeze();
            resources[key] = brush;
        }
        void Solid(string key, Color color) => Set(key, new SolidColorBrush(color));
        var surface = dark ? FromRgb(0x202329) : Colors.White;
        var emphasis = dark ? accent : strong;
        Solid("Canvas", dark ? FromRgb(0x14161A) : Colors.White);
        Solid("Surface", surface);
        Solid("Ink", FromRgb(dark ? 0xF1F3F5 : 0x1C242C));
        Solid("Muted", FromRgb(dark ? 0xB4BDC8 : 0x596471));
        Solid("Line", FromRgb(dark ? 0x393E47 : 0xE1E5EA));
        Solid("Warning", FromRgb(dark ? 0x513E1F : 0xFFF1CB));
        Solid("TrackOff", FromRgb(dark ? 0x626B78 : 0xA4ADB7));
        Solid("ButtonHover", (dark ? Colors.White : Colors.Black) with { A = 20 });
        Solid("Accent", accent);
        Solid("AccentStrong", emphasis);
        Solid("OnStrong", dark ? FromRgb(0x1C242C) : Colors.White);
        Solid("AccentPale", Mix(dark ? FromRgb(0x191B21) : Colors.White, emphasis, .038));
        Solid("AccentTint", Mix(surface, emphasis, dark ? .16 : .12));
        Solid("AccentHover", Mix(surface, emphasis, .075));
        Solid("AccentEdge", Mix(surface, emphasis, .6));
        Solid("RecorderSurface", middle);
        Solid("RecorderText", Mix(Colors.White, middle, .16));
        Solid("RecorderEdge", Mix(middle, Colors.White, .34));
        Set("RecorderBackground", new LinearGradientBrush(
            [new(start, 0), new(middle, .54), new(edge, 1)], new Point(0, .4), new Point(1, .8)));
        Set("WavePalette", new LinearGradientBrush(
            [new(waveStart, 0), new(waveMiddle, .5), new(accent, 1)], 0));
    }

    internal static Color Mix(Color a, Color b, double fraction) => Color.FromRgb(
        (byte)Math.Round(double.Lerp(a.R, b.R, fraction)), (byte)Math.Round(double.Lerp(a.G, b.G, fraction)),
        (byte)Math.Round(double.Lerp(a.B, b.B, fraction)));

    internal static double Luminance(Color color) => .2126 * color.ScR + .7152 * color.ScG + .0722 * color.ScB;
}
