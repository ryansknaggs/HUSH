using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Hush.Audio;
using Hush.Dictation;
using Hush.Speech;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Xunit;

namespace Hush.Tests;

public sealed class SpeechTests
{
    private const int Rate = RecordingFormat.SampleRate;

    [Fact]
    public void MissingOrModifiedModelsFailBeforeNativeInitialization()
    {
        var directory = Directory.CreateTempSubdirectory("HushModels-");
        var tokens = Path.Combine(directory.FullName, "tokens.txt");
        try
        {
            Assert.Throws<FileNotFoundException>(() => new SpeechEngine(directory.FullName));
            File.WriteAllText(tokens, "invalid");
            Assert.Throws<InvalidDataException>(() => new SpeechEngine(directory.FullName));
        }
        finally
        {
            File.Delete(tokens);
            directory.Delete();
        }
    }

    [Fact]
    public void LongSpeechSplitsAtAPauseAndLeavesEnoughContext()
    {
        var samples = new float[SpeechEngine.ChunkSeconds * Rate + 1];
        Array.Fill(samples, 0.3f);
        samples.AsSpan(17 * Rate, Rate / 3).Clear();
        int cut = SpeechEngine.NextChunkLength(samples);
        Assert.InRange(cut, 17 * Rate, 17 * Rate + Rate / 3);
        Assert.Equal(samples.Length - cut, SpeechEngine.NextChunkLength(samples.AsSpan(cut)));
    }

    [Fact]
    public void FullRecordingWithNoPauseAlwaysMakesBoundedProgress()
    {
        var samples = new float[RecordingFormat.MaxSamples];
        Array.Fill(samples, 0.1f);
        int offset = 0;
        while (offset < samples.Length)
        {
            int length = SpeechEngine.NextChunkLength(samples.AsSpan(offset));
            Assert.InRange(length, Rate, SpeechEngine.ChunkSeconds * Rate);
            offset += length;
        }
        Assert.Equal(samples.Length, offset);
    }

    [Fact]
    public void GainIsBoundedForNearSilenceAndRejectsInvalidSamples()
    {
        float[] quiet = [0.0001f, -0.0001f];
        SpeechEngine.NormalizeGain(quiet);
        Assert.InRange(quiet[0], 0.0002f, 0.004f);
        Assert.Equal(quiet[0], -quiet[1]);
        float[] loud = [0.7f, -0.8f];
        SpeechEngine.NormalizeGain(loud);
        Assert.Equal(0.7f, loud[0]);
        Assert.Equal(-0.8f, loud[1]);
        Assert.Throws<ArgumentException>(() => SpeechEngine.NormalizeGain([float.NaN]));
    }

    [ModelFact]
    public async Task SessionDiscardsCanceledInputsAndRecoversBeforePublishingADictation()
    {
        string input = Path.Combine(Environment.GetEnvironmentVariable("HUSH_TEST_MODELS")!, "test_wavs");
        bool english = File.Exists(Path.Combine(input, "0.wav"));
        var clip = ReadMono(Path.Combine(input, english ? "0.wav" : "en.wav"));
        var options = new Preferences { Multilingual = !english, AutoType = true };
        var recordings = new Queue<FakeInput>();
        var canceled = new FakeInput(clip);
        recordings.Enqueue(canceled);
        recordings.Enqueue(new FakeInput(null));
        recordings.Enqueue(new FakeInput(new float[Rate]));
        recordings.Enqueue(new FakeInput(clip));
        var results = new List<Transcript>();
        int targetsRequested = 0;
        using var session = new DictationSession(Dispatcher.CurrentDispatcher, recordings.Dequeue, () =>
        {
            targetsRequested++;
            return default; // Never inspect or type into a real window.
        });
        session.Completed += results.Add;
        await session.LoadAsync(options.Multilingual);
        Assert.Equal(SessionState.Ready, session.State);

        session.BeginShortcut(options);
        session.BeginShortcut(options);
        Assert.Equal(SessionState.Recording, session.State);
        Assert.True(session.IsShortcutRecording);
        Assert.Equal(0.5f, session.Level);
        session.Cancel();
        await session.EndShortcutAsync();
        Assert.True(canceled.Disposed);
        Assert.Equal(SessionState.Ready, session.State);
        Assert.Equal(1, targetsRequested);

        // A failed capture and an all-silent capture produce no transcripts.
        for (int i = 0; i < 2; i++)
        {
            await session.ToggleAsync(options);
            session.BeginShortcut(options);
            await session.EndShortcutAsync();
            Assert.Equal(SessionState.Recording, session.State);
            Assert.False(session.IsShortcutRecording);
            await session.ToggleAsync(options);
            Assert.Equal(SessionState.Ready, session.State);
            Assert.Empty(results);
        }
        Assert.Equal(1, targetsRequested); // Main-window previews stay local.

        session.BeginShortcut(options);
        var finish = session.EndShortcutAsync();
        await session.EndShortcutAsync();
        await finish;
        await session.EndShortcutAsync();
        Assert.Equal(SessionState.Ready, session.State);
        Assert.Contains(english ? "old portrait" : "country can do", Assert.Single(results).Text);
        Assert.Equal(2, targetsRequested);

        var dock = new FakeInput(clip);
        recordings.Enqueue(dock);
        await session.ToggleDockAsync(options);
        Assert.Equal(3, targetsRequested);
        Assert.False(session.IsShortcutRecording);
        session.BeginShortcut(options);
        await session.EndShortcutAsync();
        Assert.Equal(SessionState.Recording, session.State);
        dock.ReportLevel(.9f);
        dock.ReportLevel(.1f);
        Assert.Equal(.9f, session.Level);
        dock.ReportLevel(0);
        Assert.Equal(.1f, session.Level);
        await session.ToggleDockAsync(options);
        Assert.True(dock.Disposed);
        Assert.Equal(SessionState.Ready, session.State);
        Assert.Equal(0, session.Level);
        var completed = results.ToArray();
        Assert.Collection(completed,
            first => Assert.NotEmpty(first.Text),
            second => Assert.Equal(completed[0].Text, second.Text));

        var localDock = new FakeInput(clip);
        recordings.Enqueue(localDock);
        await session.ToggleDockAsync(options with { AutoType = false });
        Assert.Equal(3, targetsRequested);
        session.Cancel();
        Assert.True(localDock.Disposed);
        Assert.Equal(SessionState.Ready, session.State);
        Assert.Equal(completed, results);
    }

    private sealed class FakeInput(float[]? audio) : IAudioCapture
    {
        public bool Disposed { get; private set; }
        public event Action<float>? LevelChanged;
        public event Action? LimitReached { add { } remove { } }
        public event Action<Exception>? Failed { add { } remove { } }
        public void Start(string deviceId) => ReportLevel(.5f);
        public void ReportLevel(float level) => LevelChanged?.Invoke(level);
        public Task<float[]> StopAsync() => audio == null
            ? Task.FromException<float[]>(new IOException("Device removed."))
            : Task.FromResult(audio);
        public void Dispose() => Disposed = true;
    }

    [ModelFact]
    public void BundledEngineRecognizesQuietSpeechAcrossPausesAndResetsAfterEachUse()
    {
        string directory = Environment.GetEnvironmentVariable("HUSH_TEST_MODELS")!;
        string testAudio = Path.Combine(directory, "test_wavs");
        bool englishOnly = File.Exists(Path.Combine(testAudio, "0.wav"));
        string phrase = englishOnly ? "old portrait" : "country can do";
        var clip = ReadMono(Path.Combine(testAudio, englishOnly ? "0.wav" : "en.wav"));
        var recording = new float[21 * Rate + clip.Length];
        clip.CopyTo(recording, 0);
        for (int i = 0; i < clip.Length; i++)
            recording[21 * Rate + i] = clip[i] * 0.01f;

        using var engine = new SpeechEngine(directory);
        Assert.Throws<OperationCanceledException>(() => engine.Transcribe(clip, new CancellationToken(true)));
        string result = engine.Transcribe(recording, CancellationToken.None);
        Assert.Equal(2, result.Split(phrase, StringSplitOptions.None).Length - 1);
        Assert.Empty(engine.Transcribe(new float[Rate], CancellationToken.None));
        Assert.Empty(engine.Transcribe([], CancellationToken.None));
        var noise = new float[Rate * 2];
        var random = new Random(42);
        for (int i = 0; i < noise.Length; i++)
            noise[i] = (random.NextSingle() - 0.5f) * 0.05f;
        Assert.Empty(engine.Transcribe(noise, CancellationToken.None));
        if (!englishOnly)
        {
            string spanish = engine.Transcribe(ReadMono(Path.Combine(testAudio, "es.wav")), CancellationToken.None);
            Assert.Contains("país", spanish, StringComparison.OrdinalIgnoreCase);
        }
        engine.Dispose();
        Assert.Throws<ObjectDisposedException>(() => engine.Transcribe(clip, CancellationToken.None));
    }

    private static float[] ReadMono(string path)
    {
        using var reader = new AudioFileReader(path);
        Assert.Equal(1, reader.WaveFormat.Channels);
        ISampleProvider source = reader.WaveFormat.SampleRate == Rate ? reader : new WdlResamplingSampleProvider(reader, Rate);
        var samples = new float[checked((int)Math.Ceiling(reader.TotalTime.TotalSeconds * Rate))];
        int count = source.Read(samples, 0, samples.Length);
        return samples[..count];
    }

    private sealed class ModelFactAttribute : FactAttribute
    {
        public ModelFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HUSH_TEST_MODELS")))
                Skip = "Set HUSH_TEST_MODELS to the extracted model directory including test_wavs.";
        }
    }
}
