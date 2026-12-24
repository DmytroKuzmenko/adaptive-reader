namespace AdaptiveReader.Core.Usage;

/// <summary>
/// One request answered from stored AI output instead of a provider call. Generations are counted from their own
/// rows; cache hits need this record because a stored row can be served many times (MVP_SPEC S16).
/// </summary>
public sealed class AiCacheHit
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary><c>explanations</c> (and <c>speech</c> from Slice 11).</summary>
    public string Feature { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>Whether requests answered from storage are recorded: not in a public demo (MVP_SPEC S17).</summary>
public sealed record CacheHitRecording(bool Enabled);
