using System.Security.Cryptography;
using System.Text;

namespace AdaptiveReader.Core.Library;

public enum DocumentImportError
{
    /// <summary>The text is empty after normalisation.</summary>
    EmptyText,

    /// <summary>The text exceeds <see cref="DocumentLimits.MaxTextLength"/> characters.</summary>
    TextTooLong,

    /// <summary>A user-provided title exceeds <see cref="DocumentLimits.MaxTitleLength"/> characters.</summary>
    TitleTooLong,

    /// <summary>The text has headings but no body, so no sentence could be produced.</summary>
    NoSentences,
}

public sealed class DocumentImportException(DocumentImportError error, string message) : Exception(message)
{
    public DocumentImportError Error { get; } = error;
}

/// <summary>
/// Turns pasted text into a <see cref="Document"/> with sections and sentences (MVP_SPEC S1 to S3).
/// Pure: no database access. Duplicate detection by <see cref="Document.ContentHash"/> is the caller's job.
/// </summary>
public static class DocumentImporter
{
    private const string UntitledTitle = "Untitled";

    /// <exception cref="DocumentImportException">The input violates a rule from MVP_SPEC S1.</exception>
    public static Document Import(
        Guid userId,
        DocumentLanguage language,
        string? text,
        string? title = null,
        DateTimeOffset? createdAt = null)
    {
        if (text is { Length: > DocumentLimits.MaxTextLength })
        {
            throw new DocumentImportException(
                DocumentImportError.TextTooLong,
                $"Text exceeds {DocumentLimits.MaxTextLength} characters.");
        }

        var normalized = TextNormalizer.Normalize(text);
        if (normalized.Length == 0)
        {
            throw new DocumentImportException(DocumentImportError.EmptyText, "Text is empty.");
        }

        string resolvedTitle;
        if (string.IsNullOrWhiteSpace(title))
        {
            resolvedTitle = DefaultTitle(normalized);
        }
        else
        {
            resolvedTitle = title.Trim();
            if (resolvedTitle.Length > DocumentLimits.MaxTitleLength)
            {
                throw new DocumentImportException(
                    DocumentImportError.TitleTooLong,
                    $"Title exceeds {DocumentLimits.MaxTitleLength} characters.");
            }
        }

        var drafts = SectionSplitter.Split(normalized, resolvedTitle);
        if (drafts.Count == 0)
        {
            throw new DocumentImportException(DocumentImportError.NoSentences, "Text contains no sentences.");
        }

        var document = new Document
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            Title = resolvedTitle,
            Language = language,
            NormalizedText = normalized,
            ContentHash = ComputeContentHash(language, normalized),
            WordCount = CountWords(normalized),
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
        };

        for (var sectionOrder = 0; sectionOrder < drafts.Count; sectionOrder++)
        {
            var draft = drafts[sectionOrder];
            var section = new Section
            {
                Id = Guid.CreateVersion7(),
                DocumentId = document.Id,
                Order = sectionOrder,
                Title = Truncate(draft.Title, DocumentLimits.MaxTitleLength),
            };

            var sentenceOrder = 0;
            for (var paragraphIndex = 0; paragraphIndex < draft.Paragraphs.Count; paragraphIndex++)
            {
                foreach (var sentenceText in SentenceSplitter.Split(draft.Paragraphs[paragraphIndex], language))
                {
                    section.Sentences.Add(new Sentence
                    {
                        Id = Guid.CreateVersion7(),
                        SectionId = section.Id,
                        Order = sentenceOrder++,
                        ParagraphIndex = paragraphIndex,
                        Text = sentenceText,
                    });
                }
            }

            document.Sections.Add(section);
        }

        return document;
    }

    /// <summary>SHA-256 as lowercase hex over <c>{language code}\n{normalised text}</c>. The title is not part of it.</summary>
    public static string ComputeContentHash(DocumentLanguage language, string normalizedText) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{language.ToCode()}\n{normalizedText}")));

    /// <summary>Number of whitespace-separated tokens that contain at least one letter or digit.</summary>
    public static int CountWords(string normalizedText)
    {
        var count = 0;
        var inToken = false;
        var tokenHasLetterOrDigit = false;

        foreach (var c in normalizedText)
        {
            if (char.IsWhiteSpace(c))
            {
                if (inToken && tokenHasLetterOrDigit)
                {
                    count++;
                }

                inToken = false;
                tokenHasLetterOrDigit = false;
            }
            else
            {
                inToken = true;
                tokenHasLetterOrDigit |= char.IsLetterOrDigit(c);
            }
        }

        if (inToken && tokenHasLetterOrDigit)
        {
            count++;
        }

        return count;
    }

    private static string DefaultTitle(string normalizedText)
    {
        foreach (var line in normalizedText.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }

            var candidate = Truncate(line.Trim().TrimStart('#').Trim(), DocumentLimits.DefaultTitleLength);
            return candidate.Length > 0 ? candidate : UntitledTitle;
        }

        return UntitledTitle;
    }

    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        // Do not cut a surrogate pair in half.
        var length = char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..length].TrimEnd();
    }
}
