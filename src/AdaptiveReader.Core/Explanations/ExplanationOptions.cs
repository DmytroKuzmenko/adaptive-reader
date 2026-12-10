namespace AdaptiveReader.Core.Explanations;

/// <summary>Bound from <c>Providers:Explanation</c> (ARCHITECTURE §6.1, DECISIONS D15).</summary>
public sealed class ExplanationOptions
{
    public const string SectionName = "Providers:Explanation";

    /// <summary><c>Fake</c>, <c>OpenAI</c>, or <c>Ollama</c> (OpenAI-compatible endpoint of a local Ollama).</summary>
    public string Type { get; set; } = "Fake";

    /// <summary>Required for OpenAI; ignored by Ollama.</summary>
    public string? ApiKey { get; set; }

    public string? Model { get; set; }

    /// <summary>Optional for OpenAI; defaults to <c>http://localhost:11434/v1</c> for Ollama.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Per attempt; at most two attempts (MVP_SPEC S12).</summary>
    public int TimeoutSeconds { get; set; } = 30;

    public bool IsFake => string.Equals(Type, "Fake", StringComparison.OrdinalIgnoreCase);
}
