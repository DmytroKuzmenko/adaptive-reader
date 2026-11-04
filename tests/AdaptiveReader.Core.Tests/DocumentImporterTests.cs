using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Tests;

public class DocumentImporterTests
{
    private static readonly Guid UserId = Guid.Parse("00000000-0000-7000-8000-0000000000aa");

    private const string TwoChapterText =
        "# The Lighthouse\r\n\r\n" +
        "Mr. Hale kept the light. It was 3.5 km away.\r\n" +
        "He never complained.\r\n\r\n" +
        "Chapter 1\r\n\r\n" +
        "One morning a boat came. \"Who is there?\" he called.\r\n\r\n" +
        "Nobody answered.\r\n";

    private static Document ImportEnglish(string text, string? title = null) =>
        DocumentImporter.Import(UserId, DocumentLanguage.En, text, title);

    [Fact]
    public void Builds_ordered_sections_paragraphs_and_sentences()
    {
        var document = ImportEnglish(TwoChapterText);

        Assert.Equal(new[] { "The Lighthouse", "Chapter 1" }, document.Sections.Select(s => s.Title));
        Assert.Equal(new[] { 0, 1 }, document.Sections.Select(s => s.Order));

        var first = document.Sections[0];
        Assert.Equal(
            new[] { "Mr. Hale kept the light.", "It was 3.5 km away.", "He never complained." },
            first.Sentences.Select(s => s.Text));
        Assert.Equal(new[] { 0, 1, 2 }, first.Sentences.Select(s => s.Order));
        Assert.Equal(new[] { 0, 0, 0 }, first.Sentences.Select(s => s.ParagraphIndex));

        var second = document.Sections[1];
        Assert.Equal(
            new[] { "One morning a boat came.", "\"Who is there?\" he called.", "Nobody answered." },
            second.Sentences.Select(s => s.Text));
        Assert.Equal(new[] { 0, 1, 2 }, second.Sentences.Select(s => s.Order));
        Assert.Equal(new[] { 0, 0, 1 }, second.Sentences.Select(s => s.ParagraphIndex));
    }

    [Fact]
    public void Sentence_and_paragraph_numbering_restarts_in_every_section()
    {
        var document = ImportEnglish("# A\nOne. Two.\n\nThree.\n\n# B\nFour. Five.");

        Assert.Equal(new[] { 0, 1, 2 }, document.Sections[0].Sentences.Select(s => s.Order));
        Assert.Equal(new[] { 0, 0, 1 }, document.Sections[0].Sentences.Select(s => s.ParagraphIndex));
        Assert.Equal(new[] { 0, 1 }, document.Sections[1].Sentences.Select(s => s.Order));
        Assert.Equal(new[] { 0, 0 }, document.Sections[1].Sentences.Select(s => s.ParagraphIndex));
    }

    [Fact]
    public void Section_order_is_contiguous_after_empty_sections_are_dropped()
    {
        var document = ImportEnglish("# A\n# B\nBody B.\n\n# C\n\n# D\nBody D.");

        Assert.Equal(new[] { "B", "D" }, document.Sections.Select(s => s.Title));
        Assert.Equal(new[] { 0, 1 }, document.Sections.Select(s => s.Order));
    }

    [Fact]
    public void Sets_ids_and_foreign_keys_consistently()
    {
        var document = ImportEnglish(TwoChapterText);

        Assert.Equal(UserId, document.UserId);
        Assert.NotEqual(Guid.Empty, document.Id);

        var ids = new List<Guid> { document.Id };
        foreach (var section in document.Sections)
        {
            Assert.Equal(document.Id, section.DocumentId);
            ids.Add(section.Id);
            foreach (var sentence in section.Sentences)
            {
                Assert.Equal(section.Id, sentence.SectionId);
                ids.Add(sentence.Id);
            }
        }

        Assert.DoesNotContain(Guid.Empty, ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void Normalises_text_before_splitting()
    {
        var document = ImportEnglish("﻿First sentence.\tSecond one.\r\n\r\nThird.  \r");

        Assert.Equal("First sentence. Second one.\n\nThird.", document.NormalizedText);
        var texts = document.Sections.SelectMany(s => s.Sentences).Select(s => s.Text).ToList();
        Assert.Equal(new[] { "First sentence.", "Second one.", "Third." }, texts);
        Assert.All(texts, t => Assert.DoesNotContain('\r', t));
    }

    [Fact]
    public void Joined_sentences_of_each_paragraph_equal_the_canonical_paragraph_text()
    {
        var document = ImportEnglish(TwoChapterText);
        var drafts = SectionSplitter.Split(document.NormalizedText, document.Title);

        Assert.Equal(drafts.Count, document.Sections.Count);
        for (var s = 0; s < drafts.Count; s++)
        {
            var byParagraph = document.Sections[s].Sentences
                .GroupBy(x => x.ParagraphIndex)
                .OrderBy(g => g.Key)
                .Select(g => string.Join(' ', g.OrderBy(x => x.Order).Select(x => x.Text)))
                .ToList();

            Assert.Equal(drafts[s].Paragraphs, byParagraph);
        }
    }

    [Fact]
    public void Imports_german_text_with_the_german_abbreviation_list()
    {
        var document = DocumentImporter.Import(UserId, DocumentLanguage.De, "Dr. Müller kam am 3. Oktober an. Er blieb.");

        var sentence = document.Sections.Single().Sentences.Select(s => s.Text);
        Assert.Equal(new[] { "Dr. Müller kam am 3. Oktober an.", "Er blieb." }, sentence);
        Assert.Equal(DocumentLanguage.De, document.Language);
    }

    [Fact]
    public void Default_title_is_the_first_non_empty_line_without_leading_hashes()
    {
        Assert.Equal("My Book", ImportEnglish("\n\n## My Book\nText.").Title);
        Assert.Equal("Plain first line", ImportEnglish("Plain first line\n\nMore text.").Title);
    }

    [Fact]
    public void Default_title_is_truncated_to_120_characters()
    {
        var document = ImportEnglish(new string('x', 300) + "\n\nBody.");

        Assert.Equal(120, document.Title.Length);
    }

    [Fact]
    public void Default_title_falls_back_when_the_first_line_is_only_hashes()
    {
        Assert.Equal("Untitled", ImportEnglish("###\n\nBody text.").Title);
    }

    [Fact]
    public void Provided_title_is_trimmed_and_used_unchanged()
    {
        var document = ImportEnglish("# Heading\nBody.", "  My Title  ");

        Assert.Equal("My Title", document.Title);
        // Text before the first heading would use the title; here the heading owns the only section.
        Assert.Equal("Heading", document.Sections.Single().Title);
    }

    [Fact]
    public void Blank_title_counts_as_not_provided()
    {
        Assert.Equal("Body.", ImportEnglish("Body.", "   ").Title);
    }

    [Fact]
    public void Title_of_exactly_200_characters_is_accepted_and_201_is_rejected()
    {
        Assert.Equal(200, ImportEnglish("Body.", new string('t', 200)).Title.Length);

        var exception = Assert.Throws<DocumentImportException>(() => ImportEnglish("Body.", new string('t', 201)));
        Assert.Equal(DocumentImportError.TitleTooLong, exception.Error);
    }

    [Fact]
    public void Section_without_heading_uses_the_document_title()
    {
        var document = ImportEnglish("Just text.", "Given title");

        Assert.Equal("Given title", document.Sections.Single().Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t \n")]
    [InlineData("﻿")]
    public void Rejects_text_that_is_empty_after_normalisation(string text)
    {
        var exception = Assert.Throws<DocumentImportException>(() => ImportEnglish(text));

        Assert.Equal(DocumentImportError.EmptyText, exception.Error);
    }

    [Fact]
    public void Rejects_null_text()
    {
        var exception = Assert.Throws<DocumentImportException>(() => DocumentImporter.Import(UserId, DocumentLanguage.En, null));

        Assert.Equal(DocumentImportError.EmptyText, exception.Error);
    }

    [Fact]
    public void Rejects_text_that_has_only_headings()
    {
        var exception = Assert.Throws<DocumentImportException>(() => ImportEnglish("# One\n\nChapter 2\n\n## Three"));

        Assert.Equal(DocumentImportError.NoSentences, exception.Error);
    }

    [Fact]
    public void Text_length_limit_is_one_million_characters()
    {
        var atLimit = ImportEnglish(new string('a', DocumentLimits.MaxTextLength));
        Assert.Single(atLimit.Sections.Single().Sentences);

        var exception = Assert.Throws<DocumentImportException>(
            () => ImportEnglish(new string('a', DocumentLimits.MaxTextLength + 1)));
        Assert.Equal(DocumentImportError.TextTooLong, exception.Error);
    }

    [Fact]
    public void A_very_long_paragraph_without_terminal_punctuation_is_one_sentence()
    {
        var text = string.Join(' ', Enumerable.Repeat("word", 20_000));

        var document = ImportEnglish(text);

        Assert.Equal(text, document.Sections.Single().Sentences.Single().Text);
    }

    [Fact]
    public void Word_count_counts_tokens_with_a_letter_or_digit()
    {
        // "Hello," "world!" "123" "a-b" count; "--" and "..." do not.
        Assert.Equal(4, DocumentImporter.CountWords("Hello, world!\n123 -- ... a-b"));
        Assert.Equal(0, DocumentImporter.CountWords("-- ... !?"));
        Assert.Equal(1, DocumentImporter.CountWords("Äpfel"));
        Assert.Equal(3, ImportEnglish("# Title\nOne two.").WordCount);
    }

    [Fact]
    public void Content_hash_is_stable_lowercase_sha256_hex()
    {
        var first = ImportEnglish("Same text.");
        var second = ImportEnglish("Same text.");

        Assert.Equal(first.ContentHash, second.ContentHash);
        Assert.Matches("^[0-9a-f]{64}$", first.ContentHash);
    }

    [Fact]
    public void Content_hash_depends_on_language_and_normalised_text_but_not_on_title_or_line_endings()
    {
        var baseline = ImportEnglish("Same text.\nSecond line.");

        Assert.Equal(baseline.ContentHash, ImportEnglish("Same text.\r\nSecond line.\r\n", "Another title").ContentHash);
        Assert.NotEqual(baseline.ContentHash, ImportEnglish("Same text.\nSecond line!").ContentHash);
        Assert.NotEqual(
            baseline.ContentHash,
            DocumentImporter.Import(UserId, DocumentLanguage.De, "Same text.\nSecond line.").ContentHash);
    }

    [Fact]
    public void Uses_the_supplied_creation_time()
    {
        var createdAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var document = DocumentImporter.Import(UserId, DocumentLanguage.En, "Text.", createdAt: createdAt);

        Assert.Equal(createdAt, document.CreatedAt);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Language_codes_round_trip(string code)
    {
        Assert.True(DocumentLanguageExtensions.TryFromCode(code, out var language));
        Assert.Equal(code, language.ToCode());
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("DE")]
    [InlineData("")]
    [InlineData(null)]
    public void Unsupported_language_codes_are_rejected(string? code)
    {
        Assert.False(DocumentLanguageExtensions.TryFromCode(code, out _));
        Assert.Throws<FormatException>(() => DocumentLanguageExtensions.FromCode(code!));
    }
}
