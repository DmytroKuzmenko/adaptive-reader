namespace AdaptiveReader.Core.Library;

/// <summary>One imported text. Immutable after import except for <see cref="Title"/>.</summary>
public sealed class Document
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Title { get; set; } = string.Empty;

    public DocumentLanguage Language { get; set; }

    /// <summary>The text after <see cref="TextNormalizer"/>; the source of everything below.</summary>
    public string NormalizedText { get; set; } = string.Empty;

    /// <summary>SHA-256 (lowercase hex) of the language code and the normalised text; unique per user.</summary>
    public string ContentHash { get; set; } = string.Empty;

    public int WordCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<Section> Sections { get; set; } = [];
}
