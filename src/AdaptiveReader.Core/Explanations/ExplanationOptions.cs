namespace AdaptiveReader.Core.Explanations;

/// <summary>Bound from <c>Providers:Explanation</c> (ARCHITECTURE §6.1, DECISIONS D15).</summary>
public sealed class ExplanationOptions
{
    public const string SectionName = "Providers:Explanation";

    /// <summary><c>Fake</c> (development and tests), <c>OpenRouter</c> (paid models through OpenRouter; DECISIONS D19), or <c>OpenAI</c> (direct).</summary>
    public string Type { get; set; } = "Fake";

    /// <summary>Required for OpenRouter and OpenAI. A secret: user secrets or an environment variable, never a committed file.</summary>
    public string? ApiKey { get; set; }

    public string? Model { get; set; }

    /// <summary>Optional override of the endpoint. Defaults: OpenRouter <c>https://openrouter.ai/api/v1</c>, OpenAI its own.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Per attempt; at most two attempts (MVP_SPEC S12).</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// OpenRouter only: route only to zero-data-retention endpoints. Off by default because it excludes many models;
    /// providers that collect or train on data are always excluded (DECISIONS D19).
    /// </summary>
    public bool ZeroDataRetention { get; set; }

    public bool IsOpenRouter => string.Equals(Type, "OpenRouter", StringComparison.OrdinalIgnoreCase);

    public bool IsFake => string.Equals(Type, "Fake", StringComparison.OrdinalIgnoreCase);
}
