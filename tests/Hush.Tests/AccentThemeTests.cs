using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Hush.Dictation;
using Hush.Views;
using Xunit;

namespace Hush.Tests;

public sealed class AccentThemeTests
{
    [Fact]
    public void SystemFollowsWindowsAndExplicitModesOverrideIt()
    {
        foreach (bool windowsDark in new[] { true, false })
        {
            Assert.Equal(windowsDark, AccentTheme.IsDark(AppearanceMode.System, windowsDark));
            Assert.False(AccentTheme.IsDark(AppearanceMode.Light, windowsDark));
            Assert.True(AccentTheme.IsDark(AppearanceMode.Dark, windowsDark));
        }
    }

    [Fact]
    public void SwitchingModesKeepsAccentAndMaintainsContrast()
    {
        var resources = new ResourceDictionary();
        Color Get(string key) => ((SolidColorBrush)resources[key]).Color;
        foreach (int rgb in AccentTheme.Presets.Select(p => p.Rgb).Concat([0, 0xFFFFFF, 0x121411, 0x00FF00]))
        {
            AccentTheme.Apply(resources, rgb);
            var accent = Get("Accent");
            foreach (bool dark in new[] { true, false })
            {
                AccentTheme.Apply(resources, rgb, dark);
                Assert.Equal(accent, Get("Accent"));
                foreach (string background in new[] { "Canvas", "Surface", "AccentPale", "AccentTint", "Warning" })
                    Assert.True((dark ? Contrast(Get("Ink"), Get(background)) : Contrast(Get(background), Get("Ink"))) >= 4.5);
                Assert.True((dark ? Contrast(Get("Muted"), Get("Surface")) : Contrast(Get("Surface"), Get("Muted"))) >= 4.5);
                Assert.True((dark ? Contrast(Get("AccentStrong"), Get("OnStrong")) : Contrast(Get("OnStrong"), Get("AccentStrong"))) >= 4.5);
            }
        }
    }

    [Fact]
    public void PresetsAndExtremeCustomColorsKeepControlsLegible()
    {
        var colors = AccentTheme.Presets.Select(p => p.Rgb).ToArray();
        Assert.Contains(Preferences.DefaultAccent, colors);
        Assert.Distinct(colors);
        var resources = new ResourceDictionary();
        foreach (var rgb in colors.Concat([0, 0xFFFFFF, 0x0000FF, 0xFF0000, 0x00FF00, 0x111111, 0xFFEE33]))
        {
            AccentTheme.Apply(resources, rgb);
            var button = Assert.IsType<SolidColorBrush>(resources["Accent"]);
            var strong = Assert.IsType<SolidColorBrush>(resources["AccentStrong"]);
            var surface = Assert.IsType<LinearGradientBrush>(resources["RecorderBackground"]);
            var waveform = Assert.IsType<LinearGradientBrush>(resources["WavePalette"]);
            Assert.Equal(3, waveform.GradientStops.Count);
            Assert.True(waveform.IsFrozen);
            Assert.Equal(button.Color, waveform.GradientStops[2].Color);
            Assert.True(Contrast(button.Color, AccentTheme.FromRgb(0x1C242C)) >= 4.5);
            Assert.True(Contrast(Colors.White, strong.Color) >= 4.5);
            Assert.All(surface.GradientStops, stop => Assert.True(Contrast(Colors.White, stop.Color) >= 4.5));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => AccentTheme.Apply(resources, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccentTheme.Apply(resources, 0x1000000));
    }

    [Fact]
    public void WindowsCustomColorSlotsRoundTripWithoutSwappingChannels()
    {
        Assert.Equal(0xFC8912, AccentPicker.SwapRedBlue(0x1289FC));
        foreach (var (_, rgb) in AccentTheme.Presets)
            Assert.Equal(rgb, AccentPicker.SwapRedBlue(AccentPicker.SwapRedBlue(rgb)));
    }

    private static double Contrast(Color light, Color dark) =>
        (AccentTheme.Luminance(light) + .05) / (AccentTheme.Luminance(dark) + .05);
}
