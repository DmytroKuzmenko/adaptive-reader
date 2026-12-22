namespace AdaptiveReader.Core.Vocabulary;

/// <summary>
/// Where a vocabulary item was met. The sentence text and document title are snapshots, so the learning history
/// survives deleting the document; the references then become null.
/// </summary>
public sealed class WordEncounter
{
    public Guid Id { get; set; }

    public Guid VocabularyItemId { get; set; }

    public Guid? SentenceId { get; set; }

    public Guid? DocumentId { get; set; }

    public Guid? SectionId { get; set; }

    /// <summary>The text as it appears in the sentence (<c>ging</c> for the headword <c>gehen</c>).</summary>
    public string SurfaceForm { get; set; } = string.Empty;

    public string SentenceText { get; set; } = string.Empty;

    public string DocumentTitle { get; set; } = string.Empty;

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
