using System.Collections.Generic;
using System.Threading.Tasks;
using Hush.Windows;
using Xunit;

namespace Hush.Tests;

public sealed class WindowsTests
{
    [Fact]
    public void ShortcutListHasStableDefaultAndNoDuplicates()
    {
        Assert.Equal("Ctrl+Alt+Space", GlobalShortcut.Gestures[0]);
        Assert.Distinct(GlobalShortcut.Gestures);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", 0x11, 0x12, 0x20)]
    [InlineData("Ctrl+Shift+Space", 0x11, 0x10, 0x20)]
    [InlineData("Alt+Shift+D", 0x12, 0x10, 0x44)]
    [InlineData("Ctrl+Alt+D", 0x11, 0x12, 0x44)]
    public void HoldEndsWhenAnyRequiredKeyIsReleased(string shortcut, int first, int second, int key)
    {
        int binding = new List<string>(GlobalShortcut.Gestures).IndexOf(shortcut);
        var down = new HashSet<int> { first, second, key };
        Assert.True(GlobalShortcut.IsHeld(binding, down.Contains));
        foreach (var released in new[] { first, second, key })
        {
            down.Remove(released);
            Assert.False(GlobalShortcut.IsHeld(binding, down.Contains));
            down.Add(released);
        }
    }

    [Fact]
    public void AcceptsMultilingualTextAndCompleteSurrogatePairs()
    {
        Assert.True(TextInsertion.CanType("Café, 日本語, español, 🌍."));
        Assert.False(TextInsertion.CanType("broken \ud800"));
        Assert.False(TextInsertion.CanType("\udc00 pair"));
        Assert.False(TextInsertion.CanType("bad \ud800A"));
    }

    [Fact]
    public void NeverTypesControlCharactersOrParagraphBreaks()
    {
        for (int code = 0; code <= 0x9f; code++)
        {
            if (char.IsControl((char)code))
                Assert.False(TextInsertion.CanType($"before{(char)code}after"));
        }
        Assert.False(TextInsertion.CanType("one\u2028two"));
        Assert.False(TextInsertion.CanType("one\u2029two"));
    }

    [Fact]
    public void AutomaticTypingRequiresNonemptyBoundedText()
    {
        Assert.False(TextInsertion.CanType(""));
        Assert.False(TextInsertion.CanType("   "));
        Assert.True(TextInsertion.CanType(new string('x', 8192)));
        Assert.False(TextInsertion.CanType(new string('x', 8193)));
    }

    [Fact]
    public async Task NoCapturedTargetMeansNoInsertion()
    {
        Assert.False(default(InsertionTarget).IsValid);
        Assert.False(await TextInsertion.InsertAsync(default, "Test"));
    }
}
