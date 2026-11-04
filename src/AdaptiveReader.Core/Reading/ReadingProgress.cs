namespace AdaptiveReader.Core.Reading;

/// <summary>The saved reading position of one user in one document (MVP_SPEC S8). At most one per document.</summary>
public sealed class ReadingProgress
{
    public Guid UserId { get; set; }

    public Guid DocumentId { get; set; }

    public Guid SectionId { get; set; }

    public Guid SentenceId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
