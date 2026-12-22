using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Explanations;

/// <summary>
/// A stored explanation (ARCHITECTURE §5): AI output with the provider, model, and prompt version that produced it.
/// Never authoritative state; only an explicit save copies values into vocabulary.
/// </summary>
public sealed class GeneratedExplanation
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string CacheKey { get; set; } = string.Empty;

    public Guid SentenceId { get; set; }

    public ExplanationKind Kind { get; set; }

    public DocumentLanguage TargetLanguage { get; set; }

    public string ExplanationLanguage { get; set; } = string.Empty;

    public string SelectedText { get; set; } = string.Empty;

    public string ContextText { get; set; } = string.Empty;

    /// <summary>The validated <see cref="ExplanationContent"/> as JSON (jsonb).</summary>
    public string Result { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public string PromptVersion { get; set; } = string.Empty;

    public int? InputTokens { get; set; }

    public int? OutputTokens { get; set; }

    public int LatencyMs { get; set; }

    /// <summary>
    /// The cost reported by the provider (OpenRouter) or, failing that, estimated from <c>Providers:Pricing</c> at write
    /// time; null when neither is available (D16, D19).
    /// </summary>
    public decimal? EstimatedCostUsd { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
