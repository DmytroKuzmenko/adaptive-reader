using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Vocabulary;

/// <summary>A word or phrase the user decided to learn, identified by its normalised headword (DECISIONS D5).</summary>
public sealed class VocabularyItem
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public DocumentLanguage Language { get; set; }

    /// <summary>As the user confirmed it, casing kept for display (<c>Haus</c>).</summary>
    public string Headword { get; set; } = string.Empty;

    /// <summary>Identity key: see <see cref="HeadwordNormalizer.Normalize"/>.</summary>
    public string NormalizedHeadword { get; set; } = string.Empty;

    public VocabularyStatus Status { get; set; } = VocabularyStatus.Learning;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<WordEncounter> Encounters { get; set; } = [];
}

public enum VocabularyStatus
{
    Learning,
    Known,
}
