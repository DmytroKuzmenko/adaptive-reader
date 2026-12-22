namespace AdaptiveReader.Api.Demo;

/// <summary>
/// <c>Demo</c>: a public, read-only instance for reviewers (MVP_SPEC S17). Never enabled on the author's own instance.
/// </summary>
public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; set; }

    /// <summary>Linked from the demo banner.</summary>
    public string? RepositoryUrl { get; set; }

    /// <summary>API requests per client IP per minute.</summary>
    public int RequestsPerMinute { get; set; } = 60;
}
