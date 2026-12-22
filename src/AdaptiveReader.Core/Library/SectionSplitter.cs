using System.Text.RegularExpressions;

namespace AdaptiveReader.Core.Library;

/// <summary>A section produced by <see cref="SectionSplitter"/>: a title and its canonical paragraph texts.</summary>
/// <param name="Title">Heading text, or the document title for text before the first heading.</param>
/// <param name="Paragraphs">Non-empty paragraphs; lines joined by single spaces, whitespace runs collapsed.</param>
public sealed record SectionDraft(string Title, IReadOnlyList<string> Paragraphs);

/// <summary>Section and paragraph splitting from MVP_SPEC S2 and the first half of S3. Pure.</summary>
public static partial class SectionSplitter
{
    /// <summary>
    /// Splits normalised text at heading lines (<c>#</c> to <c>###</c> followed by a space, or a
    /// <c>Chapter/Kapitel/Teil/Part N</c> line) and each section into paragraphs at blank lines. Single line
    /// breaks inside a paragraph become spaces. Sections without paragraphs are dropped.
    /// </summary>
    public static IReadOnlyList<SectionDraft> Split(string normalizedText, string documentTitle)
    {
        var sections = new List<SectionDraft>();
        var paragraphs = new List<string>();
        var lines = new List<string>();
        var title = documentTitle;

        void FlushParagraph()
        {
            if (lines.Count == 0)
            {
                return;
            }

            paragraphs.Add(TextNormalizer.CollapseWhitespace(string.Join(' ', lines)));
            lines.Clear();
        }

        void FlushSection()
        {
            FlushParagraph();
            if (paragraphs.Count > 0)
            {
                sections.Add(new SectionDraft(title, paragraphs.ToArray()));
                paragraphs.Clear();
            }
        }

        foreach (var rawLine in normalizedText.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                FlushParagraph();
            }
            else if (TryGetHeadingTitle(line, out var headingTitle))
            {
                FlushSection();
                title = headingTitle;
            }
            else
            {
                lines.Add(line);
            }
        }

        FlushSection();
        return sections;
    }

    private static bool TryGetHeadingTitle(string line, out string title)
    {
        var hashes = 0;
        while (hashes < line.Length && line[hashes] == '#')
        {
            hashes++;
        }

        if (hashes is >= 1 and <= 3 && hashes < line.Length && line[hashes] == ' ')
        {
            title = line[(hashes + 1)..].Trim();
            if (title.Length > 0)
            {
                return true;
            }
        }

        if (ChapterLine().IsMatch(line) || GermanOrdinalChapterLine().IsMatch(line))
        {
            title = line;
            return true;
        }

        title = string.Empty;
        return false;
    }

    [GeneratedRegex(@"^(chapter|kapitel|teil|part)\s+([0-9]+|[ivxlc]+)\b.{0,60}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChapterLine();

    /// <summary>German ordinal headings common in older books: "Erstes Kapitel", "Zweiter Teil", "Drittes Buch".</summary>
    [GeneratedRegex(@"^\p{L}+(tes|ter)\s+(kapitel|teil|buch)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GermanOrdinalChapterLine();
}
