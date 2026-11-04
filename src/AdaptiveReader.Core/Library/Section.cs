namespace AdaptiveReader.Core.Library;

/// <summary>A chapter-like part of a document. Every document has at least one.</summary>
public sealed class Section
{
    public Guid Id { get; set; }

    public Guid DocumentId { get; set; }

    /// <summary>Zero-based position within the document.</summary>
    public int Order { get; set; }

    public string Title { get; set; } = string.Empty;

    public Document Document { get; set; } = null!;

    public List<Sentence> Sentences { get; set; } = [];
}
