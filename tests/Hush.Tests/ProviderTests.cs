using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Hush.AI;
using Hush.Audio;
using Hush.Dictation;
using Hush.Storage;
using Xunit;

namespace Hush.Tests;

public sealed class ProviderTests
{
    private const string Response = """{"status":"completed","output":[{"type":"reasoning"},{"type":"message","content":[{"type":"output_text","text":"Done."}]}]}""";
    private const string Claude = """{"stop_reason":"end_turn","content":[{"type":"thinking"},{"type":"text","text":"Done."}]}""";
    private const string Chat = """{"choices":[{"finish_reason":"stop","message":{"content":"Done."}}]}""";
    private const string Credential = "fake-provider-test-key";
    private static AiOptions Options(Provider provider) => new AiOptions().Select(provider.IsSpeech(), provider,
        AiConnection.Defaults(provider) with { Key = Credential, Model = "test-model" });

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            handle(request, token);
    }

    private static HttpResponseMessage Json(string value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(value, Encoding.UTF8, "application/json") };

    [Fact]
    public void ExistingProfilesDefaultToLocalAndForgettingIsIsolated()
    {
        var prefs = JsonSerializer.Deserialize<Preferences>("{}")!;
        Assert.True(prefs.IsValid());
        Assert.False(prefs.Ai.UsesSpeechApi || prefs.Ai.UsesTextApi);
        var speech = Options(Provider.OpenAISpeech);
        var both = speech.Select(false, Provider.Grok, new("grok", "other"));
        Assert.True(both.IsValid());
        Assert.False(speech.UsesTextApi);
        var revised = both.Forget(Provider.OpenAISpeech);
        Assert.False(revised.UsesSpeechApi);
        Assert.True(revised.UsesTextApi);
        Assert.Single(revised.Connections);
        Assert.False((both with { Speech = Provider.Grok }).IsValid());
        Assert.False((both with { Cleanup = Provider.Claude }).IsValid());
        Assert.DoesNotContain(Credential, speech.Connections[Provider.OpenAISpeech].ToString());
    }

    [Fact]
    public void CredentialsRoundTripOnlyInEncryptedProfile()
    {
        var dir = Directory.CreateTempSubdirectory("HushTest-");
        try
        {
            var store = new ProfileStore(dir.FullName);
            store.Save(new Preferences { Ai = Options(Provider.Claude) }, []);
            var bytes = File.ReadAllBytes(Assert.Single(dir.GetFiles()).FullName);
            Assert.DoesNotContain(Credential, Encoding.UTF8.GetString(bytes));
            Assert.Equal(Credential, store.Load().Preferences.Ai.Connections[Provider.Claude].Key);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("http://google.com/v1")]
    [InlineData("http://localhost.invalid/v1")]
    [InlineData("http://192.168.1.9/")]
    [InlineData("file:///tmp")]
    [InlineData("https://username:password@example.org/api")]
    [InlineData("https://example.org/api?key=foo")]
    [InlineData("https://example.org/api#fragment")]
    public void RejectsUnsafeEndpoints(string url)
    {
        Assert.NotNull(new AiConnection("test", Endpoint: url).Validate(Provider.Custom));
        Assert.NotNull(new AiConnection("test", Credential, url).Validate(Provider.OpenAI));
    }

    [Theory]
    [InlineData("http://localhost:8000", "/v1/chat/completions")]
    [InlineData("http://127.0.0.1:9876/v1/", "/v1/chat/completions")]
    [InlineData("http://[::1]:9999/v1", "/v1/chat/completions")]
    [InlineData("https://server.example/my/path", "/my/path")]
    public void SupportsCompatibleServers(string url, string path)
    {
        var connection = new AiConnection("model", Endpoint: url);
        Assert.Null(connection.Validate(Provider.Custom));
        Assert.Equal(path, connection.Address(Provider.Custom).AbsolutePath);
    }

    [Theory]
    [InlineData("Claude", "https://api.anthropic.com/v1/messages", Claude)]
    [InlineData("OpenAI", "https://api.openai.com/v1/responses", Response)]
    [InlineData("Grok", "https://api.grok.com/v1/responses", Response)]
    [InlineData("Custom", "http://127.0.0.1:11434/v1/chat/completions", Chat)]
    public async Task SendsOnlyTranscriptAndInstruction(string name, string address, string result)
    {
        var provider = Enum.Parse<Provider>(name);
        using var client = new HttpClient(new Handler(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(address, request.RequestUri!.ToString());
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain(Credential, body);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            Assert.Equal("test-model", root.GetProperty("model").GetString());
            var responses = provider is Provider.OpenAI or Provider.Grok;
            if (responses)
                Assert.False(root.GetProperty("store").GetBoolean());
            var messages = root.GetProperty(responses ? "input" : "messages");
            Assert.Equal(provider == Provider.Claude ? 1 : 2, messages.GetArrayLength());
            Assert.Equal("test phrase", messages.EnumerateArray().Last().GetProperty("content").GetString());
            if (provider == Provider.Claude)
            {
                Assert.Null(request.Headers.Authorization);
                Assert.Equal(Credential, Assert.Single(request.Headers.GetValues("x-api-key")));
                Assert.True(request.Headers.Contains("anthropic-version"));
                Assert.True(root.GetProperty("max_tokens").GetInt32() > 0);
                Assert.True(root.TryGetProperty("system", out _));
            }
            else
                Assert.Equal("Bearer " + Credential, request.Headers.Authorization!.ToString());
            return Json(result);
        }));
        Assert.Equal("Done.", await new ProviderClient(client).CorrectAsync(Options(provider), "test phrase", default));
    }

    [Theory]
    [InlineData("OpenAISpeech", "https://api.openai.com/v1/audio/transcriptions")]
    [InlineData("GrokSpeech", "https://api.x.ai/v1/stt")]
    [InlineData("CustomSpeech", "http://127.0.0.1:8000/v1/audio/transcriptions")]
    public async Task UploadsOnlyBoundedMonoPcmAndModel(string name, string address)
    {
        using var client = new HttpClient(new Handler(async (request, token) =>
        {
            Assert.Equal(address, request.RequestUri!.ToString());
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Assert.Equal("test-model", await form.First().ReadAsStringAsync(token));
            var file = form.Last();
            Assert.Equal("audio/wav", file.Headers.ContentType!.MediaType);
            var wav = await file.ReadAsByteArrayAsync(token);
            Assert.Equal(50, wav.Length);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
            Assert.Equal(1, BitConverter.ToInt16(wav, 22));
            Assert.Equal(16000, BitConverter.ToInt32(wav, 24));
            Assert.Equal(16, BitConverter.ToInt16(wav, 34));
            Assert.Equal(32767, BitConverter.ToInt16(wav, 48));
            return Json("""{"text":"Speech."}""");
        }));
        Assert.Equal("Speech.", await new ProviderClient(client).TranscribeAsync(
            Options(Enum.Parse<Provider>(name)), [-1, 0, 1.1f], default));
    }

    [Theory]
    [InlineData(401, "secret")]
    [InlineData(429, "secret")]
    [InlineData(307, "secret")]
    [InlineData(200, "secret")]
    [InlineData(200, """{"choices":[]}""")]
    [InlineData(200, """{"choices":[{"finish_reason":"length","message":{"content":"cut off"}}]}""")]
    public async Task RejectsInvalidResponsesWithoutRevealingBody(int code, string body)
    {
        using var client = new HttpClient(new Handler((_, _) => Task.FromResult(Json(body, (HttpStatusCode)code))));
        var error = await Assert.ThrowsAsync<ProviderException>(() =>
            new ProviderClient(client).CorrectAsync(Options(Provider.Custom), "Hello", default));
        Assert.DoesNotContain("secret", error.Message);
    }

    private sealed class Input : IAudioCapture
    {
        public bool Stopped;
        public event Action<float>? LevelChanged { add { } remove { } }
        public event Action? LimitReached { add { } remove { } }
        public event Action<Exception>? Failed { add { } remove { } }
        public void Start(string deviceId) { }
        public Task<float[]> StopAsync() { Stopped = true; return Task.FromResult<float[]>([.3f, 0]); }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LightweightSessionStopsBeforeUploadAndKeepsTranscriptIfCleanupFails(bool success)
    {
        var input = new Input();
        int count = 0;
        using var client = new HttpClient(new Handler(async (request, token) =>
        {
            Assert.True(input.Stopped);
            if (++count == 1)
                return Json("""{"text":"git hub now"}""");
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.Contains("git hub now", body);
            Assert.DoesNotContain("PrivateWord", body);
            return success ? Json(Chat.Replace("Done.", "git hub now.")) : Json("error", HttpStatusCode.Unauthorized);
        }));
        var ai = Options(Provider.OpenAISpeech).Select(false, Provider.Custom, new("model", "", "http://localhost:1234/v1"));
        var options = new Preferences { Ai = ai, Dictionary = [new("git hub", "PrivateWord")] };
        using var session = new DictationSession(Dispatcher.CurrentDispatcher, () => input, () => default, new(client));
        Transcript? transcript = null;
        session.Completed += t => transcript = t;
        await session.LoadAsync(false, true);
        session.BeginShortcut(options);
        await session.EndShortcutAsync();
        await session.EndShortcutAsync();
        Assert.Equal(SessionState.Ready, session.State);
        Assert.Equal(2, count);
        Assert.Equal(success ? "PrivateWord now." : "PrivateWord now", transcript?.Text);
        Assert.Equal(success ? "git hub now" : null, transcript?.OriginalText);
    }

    [Fact]
    public async Task CancelDuringSpeechRequestDiscardsWithoutPublishing()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new Handler(async (_, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Json("{}");
        }));
        using var session = new DictationSession(Dispatcher.CurrentDispatcher, () => new Input(), () => default, new(client));
        bool published = false;
        session.Completed += _ => published = true;
        await session.LoadAsync(false, true);
        session.BeginShortcut(new Preferences { Ai = Options(Provider.GrokSpeech) });
        var pending = session.EndShortcutAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        session.Cancel();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(published);
        Assert.Equal(SessionState.Ready, session.State);
    }
}
