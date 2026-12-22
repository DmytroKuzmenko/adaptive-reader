namespace AdaptiveReader.Core.Explanations;

/// <summary>Bound from <c>Providers:Explanation</c> (ARCHITECTURE §6.1, DECISIONS D15).</summary>
public sealed class ExplanationOptions
{
    public const string SectionName = "Providers:Explanation";

    /// <summary><c>Fake</c> (development and tests) or <c>OpenAI</c> (a paid model; DECISIONS D18).</summary>
    public string Type { get; set; } = "Fake";

    /// <summary>Required for OpenAI. A secret: user secrets or an environment variable, never a committed file.</summary>
    public string? ApiKey { get; set; }

    public string? Model { get; set; }

    /// <summary>Optional: another OpenAI-compatible endpoint (for example a regional or proxy URL). Default: OpenAI.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Per attempt; at most two attempts (MVP_SPEC S12).</summary>
    public int TimeoutSeconds { get; set; } = 30;

    public bool IsFake => string.Equals(Type, "Fake", StringComparison.OrdinalIgnoreCase);
}
