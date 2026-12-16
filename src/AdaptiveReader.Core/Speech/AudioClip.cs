using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Speech;

/// <summary>
/// Generated audio for one text (ARCHITECTURE §4): a shared cache of provider output, keyed by provider, voice,
/// language, and normalised text. Stored with provider, model, and voice; never authoritative state.
/// </summary>
public sealed class AudioClip
{
    public Guid Id { get; set; }

    public string CacheKey { get; set; } = string.Empty;

    public DocumentLanguage Language { get; set; }

    public string Text { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public string Voice { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public byte[] Data { get; set; } = [];

    /// <summary>Who caused the generation, for monthly usage (S16). The clip itself serves every user.</summary>
    public Guid? CreatedByUserId { get; set; }

    public int LatencyMs { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
