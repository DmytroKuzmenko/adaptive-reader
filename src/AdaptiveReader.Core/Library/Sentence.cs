namespace AdaptiveReader.Core.Library;

/// <summary>The smallest addressable text unit; the anchor for position, encounters, explanations, and audio.</summary>
public sealed class Sentence
{
    public Guid Id { get; set; }

    public Guid SectionId { get; set; }

    /// <summary>Zero-based position within the section.</summary>
    public int Order { get; set; }

    /// <summary>Zero-based index of the paragraph within the section. Paragraphs are not entities.</summary>
    public int ParagraphIndex { get; set; }

    public string Text { get; set; } = string.Empty;

    public Section Section { get; set; } = null!;
}
