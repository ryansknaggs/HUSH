using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Hush.AI;

internal enum Provider { Local, OpenAI, Claude, Grok, Custom, OpenAISpeech, GrokSpeech, CustomSpeech }

internal static class ProviderNames
{
    public static bool IsSpeech(this Provider provider) =>
        provider is Provider.OpenAISpeech or Provider.GrokSpeech or Provider.CustomSpeech;

    public static bool IsCustom(this Provider provider) => provider is Provider.Custom or Provider.CustomSpeech;

    public static string Label(this Provider provider) => provider switch
    {
        Provider.OpenAISpeech or Provider.OpenAI => "OpenAI",
        Provider.GrokSpeech or Provider.Grok => "Grok",
        Provider.CustomSpeech or Provider.Custom => "Custom API",
        Provider.Claude => "Claude",
        _ => "On device"
    };
}

internal sealed record AiConnection(string Model, string Key = "", string Endpoint = "")
{
    public override string ToString() => "[AI connection]";

    public static AiConnection Defaults(Provider provider) => provider switch
    {
        Provider.OpenAI => new("gpt-4.1-mini"),
        Provider.Claude => new("claude-haiku-4-5"),
        Provider.Grok => new("grok-4.7"),
        Provider.Custom => new("", Endpoint: "http://127.0.0.1:11434/v1/chat/completions"),
        Provider.OpenAISpeech => new("gpt-transcribe"),
        Provider.GrokSpeech => new("grok-voice-transcribe-2.0"),
        Provider.CustomSpeech => new("", Endpoint: "http://127.0.0.1:8000/v1/audio/transcriptions"),
        _ => new("")
    };

    public string? Validate(Provider provider)
    {
        if (!Enum.IsDefined(provider) || provider == Provider.Local)
            return "Select an API provider.";
        if (string.IsNullOrWhiteSpace(Model) || Model.Length > 256 || Model.Any(char.IsControl))
            return "Enter a model ID from your provider.";
        if (Key == null || Key.Length > 4096 || Key.Any(c => c < '!' || c > '~')
            || (Key.Length == 0 && !provider.IsCustom()))
            return "Enter a valid API key without spaces.";
        if (!provider.IsCustom())
            return Endpoint == "" ? null : "Only a custom API can use a different endpoint.";
        if (Endpoint is not { Length: > 0 and <= 2048 } || Endpoint.Any(char.IsWhiteSpace)
            || !Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri)
            || uri.UserInfo != "" || uri.Fragment != "" || uri.Query != "" || uri.Host == ""
            || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp &&
                (uri.Host == "localhost" || (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 && uri.IsLoopback)))))
            return "Use an HTTPS URL without credentials, query or fragment. HTTP is allowed only on localhost.";
        return null;
    }

    public Uri Address(Provider provider) => provider switch
    {
        Provider.OpenAI => new("https://api.openai.com/v1/responses"),
        Provider.Claude => new("https://api.anthropic.com/v1/messages"),
        Provider.Grok => new("https://api.grok.com/v1/responses"),
        Provider.OpenAISpeech => new("https://api.openai.com/v1/audio/transcriptions"),
        Provider.GrokSpeech => new("https://api.x.ai/v1/stt"),
        Provider.Custom or Provider.CustomSpeech => CustomAddress(new Uri(Endpoint),
            provider.IsSpeech() ? "audio/transcriptions" : "chat/completions"),
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    private static Uri CustomAddress(Uri uri, string pathSuffix) => uri.AbsolutePath.TrimEnd('/') switch
    {
        "" => new(uri, "/v1/" + pathSuffix),
        var path when path.EndsWith("/v1", StringComparison.Ordinal) => new(uri.AbsoluteUri.TrimEnd('/') + "/" + pathSuffix),
        _ => uri
    };
}

internal sealed record AiOptions
{
    public Provider Speech { get; init; }
    public Provider Cleanup { get; init; }
    public Dictionary<Provider, AiConnection> Connections { get; init; } = [];

    [JsonIgnore] public bool UsesSpeechApi => Speech != Provider.Local;
    [JsonIgnore] public bool UsesTextApi => Cleanup != Provider.Local;
    public bool IsValid() => Connections is { Count: <= 7 }
        && (!UsesSpeechApi || Speech.IsSpeech() && Connections.ContainsKey(Speech))
        && (!UsesTextApi || !Cleanup.IsSpeech() && Connections.ContainsKey(Cleanup))
        && Connections.All(x => x.Value != null && x.Value.Validate(x.Key) == null);

    public AiOptions Select(bool speech, Provider provider, AiConnection connection)
    {
        var next = this with { Speech = speech ? provider : Speech, Cleanup = speech ? Cleanup : provider,
            Connections = new(Connections) };
        if (provider != Provider.Local)
            next.Connections[provider] = connection;
        return next;
    }

    public AiOptions Forget(Provider provider)
    {
        var next = this with { Speech = Speech == provider ? Provider.Local : Speech,
            Cleanup = Cleanup == provider ? Provider.Local : Cleanup, Connections = new(Connections) };
        next.Connections.Remove(provider);
        return next;
    }
}
