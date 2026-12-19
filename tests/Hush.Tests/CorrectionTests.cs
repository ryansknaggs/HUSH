using System;
using System.IO;
using System.Linq;
using System.Threading;
using Hush.Correction;
using Hush.Dictation;
using Xunit;

namespace Hush.Tests;

public sealed class CorrectionTests
{
    private const string Meeting = "Let's meet Tuesday, actually, make that Wednesday.";
    private const string RepeatedMeeting = "Let's meet Tuesday, actually I mean let's meet Wednesday.";
    private static readonly string ModelDirectory = Path.Combine(AppContext.BaseDirectory, "correction");

    [Fact]
    public void OrdinaryOrDisabledDictationDoesNotRequireCorrectionAssets()
    {
        using var processor = new DictationProcessor("missing");
        Assert.Equal(new ProcessedText("I like Tuesday."), processor.Process("Um, I like Tuesday.", new(), default));
        Assert.Equal(new ProcessedText(Meeting), processor.Process(Meeting, new() { SelfCorrection = false }, default));
        Assert.Equal(new ProcessedText(Meeting), processor.Process(Meeting, new() { Multilingual = true }, default));
        Assert.Equal(new ProcessedText(Meeting, CorrectionUnavailable: true), processor.Process(Meeting, new(), default));
        Assert.Throws<OperationCanceledException>(() => processor.Process(Meeting, new(), new CancellationToken(true)));
    }

    [Fact]
    public void InvalidAssetsDoNotBlockDictionaryOrFillerCleanup()
    {
        var directory = Directory.CreateTempSubdirectory("HushCorrection-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "tokenizer.json"), "{}");
            using var processor = new DictationProcessor(directory.FullName);
            var options = new Preferences { Dictionary = [new("Wednesday", "WED")] };
            var result = processor.Process("Um, let's meet Tuesday, actually, make that Wednesday.", options, default);
            Assert.Equal(new ProcessedText("Let's meet Tuesday, actually, make that WED.", CorrectionUnavailable: true), result);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SkipsWholeUncertainSpansAndUnrelatedDeletions()
    {
        string Apply(float[] scores) => SpokenCorrections.Apply(Meeting, (_, _) => scores, default);
        Assert.Equal(Meeting, Apply([0, 0, .95f, 1, 1, 1, 0]));
        Assert.Equal(Meeting, Apply([0, 0, .20f, 1, 1, 1, 0]));
        Assert.Equal(Meeting, Apply([0, 0, 1, 1, 1, 1, .40f]));
        Assert.Equal(Meeting, Apply([0, 0, 0, 1, 1, 1, 0]));
        Assert.Equal("Let's meet Wednesday.", Apply([1, 0, 1, 1, 1, 1, 0]));
        Assert.Throws<InvalidDataException>(() => Apply([0, 0, 1, 1, 1, 1, float.NaN]));
        Assert.Throws<InvalidDataException>(() => Apply([1]));
    }

    [Fact]
    public void RepeatedOpeningRequiresConfidentDeletionAndRetentionThroughTheReplacement()
    {
        string Apply(float[] scores) => SpokenCorrections.Apply(RepeatedMeeting, (_, _) => scores, default);
        Assert.Equal("Let's meet Wednesday.", Apply([1, 1, 1, 1, 1, 1, 0, 0, 0]));
        Assert.Equal(RepeatedMeeting, Apply([0, 0, 1, 1, 1, 1, 0, 0, 0]));
        Assert.Equal(RepeatedMeeting, Apply([1, .8f, 1, 1, 1, 1, 0, 0, 0]));
        Assert.Equal(RepeatedMeeting, Apply([1, 1, 1, 1, 1, 1, 0, .3f, 0]));
        Assert.Equal(RepeatedMeeting, Apply([1, 1, 1, 1, 1, 1, 0, 0, .3f]));
    }

    [Theory]
    [InlineData("Let's meet Tuesday, I mean let's meet.")]
    [InlineData("Let's meet Tuesday, I mean let's eat Wednesday.")]
    [InlineData("Let's meet Tuesday, I mean let's meet Wednesday too.")]
    [InlineData("Let's meet Tuesday, I mean let's meet at 3.")]
    [InlineData("Let's meet Tuesday, I mean let's meet not Wednesday.")]
    [InlineData("I want tea, I mean I want tea with milk.")]
    [InlineData("I called Tuesday. Actually I called twice.")]
    public void RepeatedOpeningDoesNotJustifyDeletingAQualification(string text)
    {
        Assert.Equal(text, SpokenCorrections.Apply(text, (words, _) =>
        {
            var scores = new float[words.Length];
            int cue = Array.FindIndex(words, word => word is "mean" or "Actually");
            Array.Fill(scores, 1f, 0, cue + 1);
            return scores;
        }, default));
    }

    [Theory]
    [InlineData("Tuesday, actually, and Wednesday.")]
    [InlineData("Tuesday, actually, at 9.")]
    [InlineData("Tuesday, actually, if possible.")]
    [InlineData("Yesterday. Actually I called twice.")]
    [InlineData("Never Tuesday, actually Wednesday.")]
    [InlineData("“Tuesday, actually Wednesday.”")]
    [InlineData("Five apples, make that six.")]
    [InlineData("Tuesday, actually, make that.")]
    public void RejectsUnsafeEditsEvenWhenTaggerIsConfident(string text)
    {
        Assert.Equal(text, SpokenCorrections.Apply(text, (words, _) =>
        {
            var scores = Enumerable.Repeat(1f, words.Length).ToArray();
            scores[Array.FindIndex(words, w => w.StartsWith("actually") || w == "that") + 1] = 0;
            return scores;
        }, default));
    }

    [Fact]
    public void KeepsContextAndAppliesEachCorrectionOnceAcrossBlockBoundaries()
    {
        string prefix = string.Join(" ", Enumerable.Repeat("word", 79));
        var text = $"{prefix} Tuesday, actually Wednesday. {prefix} Blue, sorry green.";
        int calls = 0;
        var output = SpokenCorrections.Apply(text, (words, _) =>
        {
            Assert.InRange(words.Length, 1, TidyTokenizer.MaxWords);
            calls++;
            return Array.ConvertAll(words, word => word is "Tuesday," or "actually" or "Blue," or "sorry" ? 1f : 0f);
        }, default);
        Assert.Equal($"{prefix} Wednesday. {prefix} green.", output);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void BoundedInputsAndSentenceCapitalization()
    {
        Assert.Equal("Blue.", SpokenCorrections.Apply("Red, I mean blue.", (_, _) => [1, 1, 1, 0], default));
        var longWord = new string('a', TidyTokenizer.MaxWordLength + 1);
        var text = longWord + " " + Meeting;
        Assert.Equal(text, SpokenCorrections.Apply(text, (_, _) => throw new InvalidOperationException(), default));
    }

    [ModelFact]
    public void LocalTaggerCorrectsEnglishAndPreservesTheOriginal()
    {
        using var processor = new DictationProcessor(ModelDirectory);
        void Check(string input, string expected)
        {
            var result = processor.Process(input, new Preferences(), default);
            Assert.False(result.CorrectionUnavailable);
            Assert.Equal(expected, result.Text);
            Assert.Equal(input == expected ? null : input, result.Original);
        }
        Check(Meeting, "Let's meet Wednesday.");
        Check(RepeatedMeeting, "Let's meet Wednesday.");
        Check("Let's meet Tuesday. Actually, I mean, Let's meet Wednesday.", "Let's meet Wednesday.");
        Check("Let’s meet Tuesday, I mean let's meet Wednesday at 3.", "Let's meet Wednesday at 3.");
        Check("I want coffee, I mean I want tea.", "I want tea.");
        Check("We should meet on Tuesday. Actually, I mean we should meet on Wednesday.", "We should meet on Wednesday.");
        Check("Tuesday, actually, make that Wednesday.", "Wednesday.");
        Check("Let's meet Tuesday, actually make it Wednesday.", "Let's meet Wednesday.");
        Check("Let's meet Tuesday. Actually, make that Wednesday.", "Let's meet Wednesday.");
        Check("Let's meet Tuesday actually make that Wednesday.", "Let's meet Wednesday.");
        Check("Let's meet Tuesday, no wait Thursday.", "Let's meet Thursday.");
        Check("Send it to Alex, sorry, to Jordan.", "Send it to Jordan.");
        Check("I want red, I mean blue.", "I want blue.");
        Check("Let's meet Tuesday, scratch that, Thursday.", "Let's meet Thursday.");
        Check("Meet me at 2, actually 3.", "Meet me at 3.");
        Check("Meet me at 3 p.m., actually 4 p.m., please.", "Meet me at 4 p.m., please.");
        Check("I need five apples, no wait, six apples.", "I need six apples.");
        Check("The meeting is on Tuesday, actually Wednesday, at 3, no wait 4.", "The meeting is on Wednesday, at 4.");
        foreach (var unchanged in new[] { "I actually like Tuesday.", "I like Tuesday, actually, and Wednesday.",
            "I called James yesterday. Actually I called him twice.", "Can you make it Friday?",
            "I called Tuesday. Actually I called twice.", "Let's meet Tuesday, I mean let's meet Wednesday too.",
            "Can you actually make that Wednesday?", "I mean what I say.", "I'm sorry, I missed your call.",
            "Let's meet on Tuesday, actually, at 9.", "Send the report on Tuesday, actually, make that.",
            "I need five apples, actually, make that six.", "I want to order five apples, actually, make that six." })
            Check(unchanged, unchanged);

        var options = new Preferences { Dictionary = [new("Wednesday", "WED")] };
        Assert.Equal(new ProcessedText("Let's meet WED.", Meeting), processor.Process(Meeting, options, default));
    }

    private sealed class ModelFactAttribute : FactAttribute
    {
        public ModelFactAttribute()
        {
            if (!File.Exists(Path.Combine(ModelDirectory, "tagger.onnx")))
                Skip = "The Yapp Tidy model is not installed.";
        }
    }
}
