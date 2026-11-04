namespace AdaptiveReader.Core.Users;

/// <summary>The identity anchor for ownership. No credentials are stored (see DECISIONS D6).</summary>
public sealed class User
{
    public Guid Id { get; set; }

    /// <summary>Language explanations are written in (BCP-47 tag, default <c>en</c>).</summary>
    public string ExplanationLanguage { get; set; } = "en";

    public DateTimeOffset CreatedAt { get; set; }
}
