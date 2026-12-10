using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Tests;

public class SectionSplitterTests
{
    private const string DocTitle = "Doc";

    private static IReadOnlyList<SectionDraft> Split(string text) =>
        SectionSplitter.Split(TextNormalizer.Normalize(text), DocTitle);

    [Fact]
    public void Text_without_headings_is_one_section_with_the_document_title()
    {
        var sections = Split("First paragraph.\n\nSecond paragraph.");

        var section = Assert.Single(sections);
        Assert.Equal(DocTitle, section.Title);
        Assert.Equal(new[] { "First paragraph.", "Second paragraph." }, section.Paragraphs);
    }

    [Fact]
    public void Markdown_headings_start_sections_and_are_removed_from_the_body()
    {
        var sections = Split("# One\nBody one.\n\n## Two\nBody two.\n\n### Three\nBody three.");

        Assert.Equal(new[] { "One", "Two", "Three" }, sections.Select(s => s.Title));
        Assert.Equal(new[] { "Body one." }, sections[0].Paragraphs);
        Assert.Equal(new[] { "Body two." }, sections[1].Paragraphs);
        Assert.Equal(new[] { "Body three." }, sections[2].Paragraphs);
    }

    [Theory]
    [InlineData("Chapter 1")]
    [InlineData("chapter 12")]
    [InlineData("CHAPTER IV")]
    [InlineData("Kapitel 2")]
    [InlineData("KAPITEL 3: Der Anfang")]
    [InlineData("Teil III")]
    [InlineData("Part x")]
    [InlineData("Part 2 – The Return")]
    [InlineData("Erstes Kapitel")]
    [InlineData("Sechsunddreißigstes Kapitel")]
    [InlineData("ZWEITER TEIL")]
    [InlineData("Drittes Buch")]
    public void Chapter_lines_are_headings_and_keep_their_text_as_title(string heading)
    {
        var sections = Split($"{heading}\nBody text.");

        var section = Assert.Single(sections);
        Assert.Equal(heading, section.Title);
        Assert.Equal(new[] { "Body text." }, section.Paragraphs);
    }

    [Theory]
    [InlineData("#NoSpace")]
    [InlineData("#### Four hashes")]
    [InlineData("Chapter")]
    [InlineData("Chapter one")]
    [InlineData("Chapters 1")]
    [InlineData("The Chapter 1 is long")]
    [InlineData("Das erste Kapitel")]
    [InlineData("Erstes Kapitel und mehr")]
    [InlineData("Kapitel")]
    public void Lines_that_do_not_match_the_heading_rules_are_body_text(string line)
    {
        var sections = Split($"{line}\nMore text.");

        var section = Assert.Single(sections);
        Assert.Equal(DocTitle, section.Title);
        Assert.Equal(new[] { $"{line} More text." }, section.Paragraphs);
    }

    [Fact]
    public void Chapter_line_with_more_than_sixty_characters_after_the_number_is_not_a_heading()
    {
        var longLine = "Chapter 1 " + new string('x', 61);

        var section = Assert.Single(Split($"{longLine}\n\nBody."));

        Assert.Equal(DocTitle, section.Title);
    }

    [Fact]
    public void Text_before_the_first_heading_becomes_a_section_with_the_document_title()
    {
        var sections = Split("Intro text.\n\n# Chapter A\nBody.");

        Assert.Equal(new[] { DocTitle, "Chapter A" }, sections.Select(s => s.Title));
        Assert.Equal(new[] { "Intro text." }, sections[0].Paragraphs);
    }

    [Fact]
    public void Heading_immediately_followed_by_another_heading_produces_no_section()
    {
        var sections = Split("# A\n# B\nBody.");

        var section = Assert.Single(sections);
        Assert.Equal("B", section.Title);
    }

    [Fact]
    public void Sections_without_body_are_dropped_wherever_they_occur()
    {
        var sections = Split("# A\nBody A.\n\n# B\n\n\n# C\nBody C.\n\n# D");

        Assert.Equal(new[] { "A", "C" }, sections.Select(s => s.Title));
    }

    [Fact]
    public void Text_consisting_only_of_headings_has_no_sections()
    {
        Assert.Empty(Split("# A\n\nChapter 2\n\n## B"));
    }

    [Fact]
    public void A_heading_ends_the_current_paragraph_even_without_blank_lines()
    {
        var sections = Split("Some text\n# Heading\nMore text");

        Assert.Equal(new[] { DocTitle, "Heading" }, sections.Select(s => s.Title));
        Assert.Equal(new[] { "Some text" }, sections[0].Paragraphs);
        Assert.Equal(new[] { "More text" }, sections[1].Paragraphs);
    }

    [Fact]
    public void Single_line_breaks_inside_a_paragraph_become_spaces()
    {
        var section = Assert.Single(Split("line one\nline two\nline   three"));

        Assert.Equal(new[] { "line one line two line three" }, section.Paragraphs);
    }

    [Fact]
    public void One_or_more_blank_lines_separate_paragraphs()
    {
        var section = Assert.Single(Split("a\n\nb\n\n\n\nc"));

        Assert.Equal(new[] { "a", "b", "c" }, section.Paragraphs);
    }

    [Fact]
    public void Heading_title_is_trimmed_of_the_hash_prefix_and_whitespace()
    {
        var sections = Split("##   Spaced title   \nBody.");

        Assert.Equal("Spaced title", Assert.Single(sections).Title);
    }

    [Fact]
    public void Indented_headings_are_recognised()
    {
        var sections = Split("  # Indented\nBody.");

        Assert.Equal("Indented", Assert.Single(sections).Title);
    }
}
