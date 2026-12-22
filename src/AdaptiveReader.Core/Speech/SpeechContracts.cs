using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Speech;

public sealed record SpeechRequest(DocumentLanguage Language, string Text, string Voice);

public sealed record SpeechResult(byte[] Audio, string ContentType, string Provider, string Model, string Voice);

/// <summary>
/// The text-to-speech boundary (ARCHITECTURE §6.2). One real implementation in <c>Providers</c> (Soniox, D19), a fake in
/// Core. The implementation owns retries: at most two attempts, transient failures only.
/// </summary>
public interface ITextToSpeechProvider
{
    /// <summary>The provider name that is part of the clip cache key.</summary>
    string Name { get; }

    /// <exception cref="SpeechProviderException">Both attempts failed, or a non-transient failure occurred.</exception>
    Task<SpeechResult> SynthesizeAsync(SpeechRequest request, CancellationToken ct);
}

public sealed class SpeechProviderException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Bound from <c>Providers:Speech</c> (ARCHITECTURE §6.2, DECISIONS D19).</summary>
public sealed class SpeechOptions
{
    public const string SectionName = "Providers:Speech";

    /// <summary><c>Fake</c> or <c>Soniox</c>.</summary>
    public string Type { get; set; } = "Fake";

    public string? ApiKey { get; set; }

    /// <summary>Soniox model id; <c>tts-rt-v2</c> is the current one.</summary>
    public string Model { get; set; } = "tts-rt-v2";

    /// <summary>Voice per language (<c>de</c>, <c>en</c>): server configuration, not a user setting (MVP_SPEC S13).</summary>
    public Dictionary<string, string> Voices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? BaseUrl { get; set; }

    public int TimeoutSeconds { get; set; } = 30;

    public bool IsFake => string.Equals(Type, "Fake", StringComparison.OrdinalIgnoreCase);

    public string VoiceFor(DocumentLanguage language) =>
        Voices.TryGetValue(language.ToCode(), out var voice) && !string.IsNullOrWhiteSpace(voice) ? voice : "default";
}
