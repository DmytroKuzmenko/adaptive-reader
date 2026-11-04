namespace AdaptiveReader.Core.Library;

/// <summary>
/// Rule-based sentence splitter from MVP_SPEC S3. Pure; no linguistic parser. Allowed to be imperfect, never lossy:
/// it only cuts the canonical paragraph text at whitespace positions, so joining the result with single spaces
/// reproduces <see cref="TextNormalizer.CollapseWhitespace"/> of the input exactly.
/// </summary>
public static class SentenceSplitter
{
    private static readonly string[] GermanAbbreviations =
        ["z. B.", "bzw.", "usw.", "Dr.", "Nr.", "ca.", "evtl.", "Hr.", "Fr."];

    private static readonly string[] EnglishAbbreviations =
        ["Mr.", "Mrs.", "Ms.", "Dr.", "e.g.", "i.e.", "etc.", "vs."];

    // Quotes and brackets that may directly follow a sentence terminator.
    private const string Closers = "\"”“’‘'«)]";

    // Quotes that may open the next sentence. Brackets are deliberately not included (S3).
    private const string OpeningQuotes = "\"“„‘‚'»«";

    // Characters skipped in front of a token when deciding whether it is a number or an initial.
    private const string OpeningPunctuation = "([{\"“„‘‚'«»";

    public static IReadOnlyList<string> Split(string paragraph, DocumentLanguage language)
    {
        var text = TextNormalizer.CollapseWhitespace(paragraph);
        if (text.Length == 0)
        {
            return [];
        }

        var abbreviations = language == DocumentLanguage.De ? GermanAbbreviations : EnglishAbbreviations;
        var sentences = new List<string>();
        var start = 0;
        var i = 0;

        while (i < text.Length)
        {
            if (!IsTerminator(text[i]))
            {
                i++;
                continue;
            }

            var runStart = i;
            var runEnd = i;
            while (runEnd + 1 < text.Length && IsTerminator(text[runEnd + 1]))
            {
                runEnd++;
            }

            var end = runEnd + 1;
            while (end < text.Length && Closers.Contains(text[end]))
            {
                end++;
            }

            i = end;
            if (end >= text.Length)
            {
                break;
            }

            // The text is canonical, so a boundary is exactly one space followed by the next sentence.
            if (text[end] != ' ' || !StartsSentence(text[end + 1]))
            {
                continue;
            }

            if (runStart == runEnd && text[runEnd] == '.' && IsNonBoundaryPeriod(text, runEnd, abbreviations))
            {
                continue;
            }

            sentences.Add(text[start..end]);
            start = end + 1;
            i = start;
        }

        sentences.Add(text[start..]);
        return sentences;
    }

    private static bool IsTerminator(char c) => c is '.' or '!' or '?' or '…';

    private static bool StartsSentence(char c) => char.IsUpper(c) || char.IsDigit(c) || OpeningQuotes.Contains(c);

    /// <summary>
    /// True when the period at <paramref name="period"/> belongs to an abbreviation from the language list,
    /// follows a single uppercase letter (an initial), or follows a token of one to four digits (an ordinal).
    /// </summary>
    private static bool IsNonBoundaryPeriod(string text, int period, string[] abbreviations)
    {
        foreach (var abbreviation in abbreviations)
        {
            for (var k = 0; k < abbreviation.Length; k++)
            {
                if (abbreviation[k] != '.')
                {
                    continue;
                }

                var abbreviationStart = period - k;
                if (abbreviationStart < 0 || abbreviationStart + abbreviation.Length > text.Length)
                {
                    continue;
                }

                if (abbreviationStart > 0 && char.IsLetterOrDigit(text[abbreviationStart - 1]))
                {
                    continue;
                }

                if (string.Compare(text, abbreviationStart, abbreviation, 0, abbreviation.Length, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return true;
                }
            }
        }

        var tokenStart = period;
        while (tokenStart > 0 && text[tokenStart - 1] != ' ')
        {
            tokenStart--;
        }

        while (tokenStart < period && OpeningPunctuation.Contains(text[tokenStart]))
        {
            tokenStart++;
        }

        var length = period - tokenStart;
        if (length == 1 && char.IsUpper(text[tokenStart]))
        {
            return true;
        }

        if (length is >= 1 and <= 4)
        {
            for (var j = tokenStart; j < period; j++)
            {
                if (!char.IsDigit(text[j]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }
}
