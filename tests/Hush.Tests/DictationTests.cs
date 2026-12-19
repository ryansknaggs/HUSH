using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Hush.Dictation;
using Hush.Storage;
using Hush.Windows;
using Xunit;

namespace Hush.Tests;

public sealed class DictationTests
{
    [Theory]
    [InlineData("Um, can you, uh, check that?", "Can you check that?")]
    [InlineData("Uh...  ", "")]
    [InlineData("  I   like my umbrella.   ", "I like my umbrella.")]
    [InlineData("Um,   bring the cables.", "Bring the cables.")]
    [InlineData("A\r\nB", "A B")]
    public void NormalizesTranscripts(string input, string expected) =>
        Assert.Equal(expected, TranscriptFormatter.Format(input, new()));

    [Fact]
    public void EnglishCleanupCanBeDisabled()
    {
        const string input = "Um, testing.";
        Assert.Equal(input, TranscriptFormatter.Format(input, new() { CleanFillers = false }));
        Assert.Equal(input, TranscriptFormatter.Format(input, new() { Multilingual = true }));
    }

    [Fact]
    public void DictionaryUsesLiteralLongestWholePhraseOnce()
    {
        var prefs = new Preferences
        {
            Dictionary = [new("red", "$1"), new("red dog", "Red.Dog"), new("red.dog", "Clip"), new("C++", "C plus plus")]
        };
        Assert.Equal("Red.Dog, $1, redwood, C plus plus, Clip.",
            TranscriptFormatter.Format("RED dog, red, redwood, C++, red.dog.", prefs));
        Assert.False((prefs with { Dictionary = [new("one", "a"), new("ONE", "b")] }).IsValid());
        Assert.False(new Replacement("a", "b\tc").IsValid());
    }

    [Fact]
    public void OlderPreferencesDefaultToBottomCenter()
    {
        var options = System.Text.Json.JsonSerializer.Deserialize<Preferences>("{}")!;
        Assert.True(options.IsValid());
        Assert.True(options.SelfCorrection);
        Assert.Equal(Preferences.DefaultAccent, options.AccentColor);
        Assert.Equal(AppearanceMode.System, options.Appearance);
        Assert.False((options with { Appearance = (AppearanceMode)42 }).IsValid());
        Assert.Empty(options.CustomColors);
        Assert.False((options with { AccentColor = 0x1000000 }).IsValid());
        Assert.False((options with { CustomColors = [-1] }).IsValid());
        Assert.False((options with { CustomColors = new int[17] }).IsValid());
        Assert.Equal(new DockPosition(DockEdge.Bottom, 0.5), options.Dock);
        Assert.False((options with { Dock = new DockPosition(Offset: double.NaN) }).IsValid());
        Assert.False((options with { Dock = null! }).IsValid());
    }

    [Fact]
    public void ProfileIsEncryptedAndHistoryIsOptIn()
    {
        var directory = Directory.CreateTempSubdirectory("HushProfile-");
        var store = new ProfileStore(directory.FullName);
        var options = new Preferences { SelfCorrection = false, Dictionary = [new("my term", "MyTerm")],
            AccentColor = 0xA244BC, CustomColors = [0xA244BC, 0x00A098], Appearance = AppearanceMode.Dark,
            Dock = new DockPosition(DockEdge.Left, .42, @"\\.\DISPLAY2") };
        Transcript[] history = [new("Private transcript", DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5))
            { OriginalText = "Uncorrected private transcript" }];
        try
        {
            Assert.Empty(store.Load().History);
            store.Save(options, history);
            Assert.Empty(store.Load().History);
            store.Save(options with { RememberHistory = true }, history);
            var saved = store.Load();
            Assert.Equal(history[0] with { OriginalText = null }, Assert.Single(saved.History));
            Assert.False(saved.Preferences.SelfCorrection);
            Assert.Equal(options.AccentColor, saved.Preferences.AccentColor);
            Assert.Equal(AppearanceMode.Dark, saved.Preferences.Appearance);
            Assert.Equal(options.CustomColors, saved.Preferences.CustomColors);
            Assert.Equal(options.Dictionary, saved.Preferences.Dictionary);
            Assert.Equal(options.Dock, saved.Preferences.Dock);

            var file = Assert.Single(directory.GetFiles());
            string binary = Encoding.UTF8.GetString(File.ReadAllBytes(file.FullName));
            Assert.DoesNotContain("Private transcript", binary);
            Assert.DoesNotContain("MyTerm", binary);

            store.Save(options, history);
            Assert.Empty(store.Load().History);
            File.WriteAllText(file.FullName, "bad");
            Assert.ThrowsAny<CryptographicException>(() => store.Load());
            Assert.Equal("bad", File.ReadAllText(file.FullName));
        }
        finally
        {
            foreach (var file in directory.GetFiles())
                file.Delete();
            directory.Delete();
        }
    }
}
