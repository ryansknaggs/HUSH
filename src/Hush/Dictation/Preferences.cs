using System;
using System.Linq;
using System.Text.Json.Serialization;
using Hush.Windows;
using Hush.AI;

namespace Hush.Dictation;

internal enum AppearanceMode { System, Light, Dark }

internal sealed record Preferences
{
    public AiOptions Ai { get; init; } = new();
    public AppearanceMode Appearance { get; init; } = AppearanceMode.System;
    public const int DefaultAccent = 0xD0FA85;
    public int AccentColor { get; init; } = DefaultAccent;
    public int[] CustomColors { get; init; } = [];
    public string Shortcut { get; init; } = "Ctrl+Alt+Space";
    public string DeviceId { get; init; } = "";
    public bool Multilingual { get; init; }
    public bool AutoType { get; init; } = true;
    public bool CleanFillers { get; init; } = true;
    public bool SelfCorrection { get; init; } = true;
    public bool RememberHistory { get; init; }
    public DockPosition Dock { get; init; } = new();
    public Replacement[] Dictionary { get; init; } = [];

    public bool IsValid() => Shortcut is { Length: > 0 and <= 40 } && DeviceId is { Length: <= 1024 }
        && Ai?.IsValid() == true && Enum.IsDefined(Appearance) && AccentColor is >= 0 and <= 0xFFFFFF && CustomColors is { Length: <= 16 }
        && CustomColors.All(color => color is >= 0 and <= 0xFFFFFF)
        && Dock?.IsValid() == true && Dictionary is { Length: <= Replacement.MaxCount }
        && Dictionary.All(r => r?.IsValid() == true)
        && Dictionary.Select(r => r.Heard).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Dictionary.Length;
}

internal sealed record Replacement(string Heard, string Written)
{
    public const int MaxCount = 250;
    public const int MaxLength = 100;
    public bool IsValid() => ValidTerm(Heard) && ValidTerm(Written);
    private static bool ValidTerm(string? value) =>
        value is { Length: > 0 and <= MaxLength } && value.Trim() == value
        && !value.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');
}

internal sealed record Transcript(string Text, DateTimeOffset Timestamp, TimeSpan Duration)
{
    // Only the final text can be persisted, even with saved history enabled.
    [JsonIgnore] public string? OriginalText { get; init; }
    public const int Capacity = 50;
    public const int MaxLength = 20000;
    public string Details => $"{Timestamp.LocalDateTime:MMM d, h:mm tt}    ·    {Duration:mm\\:ss}";
    public bool IsValid() => !string.IsNullOrWhiteSpace(Text) && Text.Length <= MaxLength
        && Duration >= TimeSpan.Zero && Duration.TotalSeconds <= RecordingFormat.MaxSeconds;
}
