using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Tests;

public class TextNormalizerTests
{
    [Fact]
    public void Removes_byte_order_mark()
    {
        Assert.Equal("Hello", TextNormalizer.Normalize("﻿Hello"));
    }

    [Fact]
    public void Converts_all_line_ending_styles_to_line_feed()
    {
        Assert.Equal("a\nb\nc", TextNormalizer.Normalize("a\r\nb\rc"));
    }

    [Theory]
    [InlineData("a\tb", "a b")]
    [InlineData("a b", "a b")]
    [InlineData("a b", "a b")]
    public void Turns_tabs_and_non_breaking_spaces_into_regular_spaces(string input, string expected)
    {
        Assert.Equal(expected, TextNormalizer.Normalize(input));
    }

    [Fact]
    public void Removes_trailing_whitespace_from_every_line()
    {
        Assert.Equal("a\nb", TextNormalizer.Normalize("a  \nb\t\n"));
    }

    [Fact]
    public void Whitespace_only_lines_become_empty_lines()
    {
        Assert.Equal("a\n\nb", TextNormalizer.Normalize("a\n    \nb"));
    }

    [Fact]
    public void Removes_leading_and_trailing_blank_lines()
    {
        Assert.Equal("Hello", TextNormalizer.Normalize("\n\n  \nHello\n\n \n"));
    }

    [Fact]
    public void Keeps_indentation_and_internal_spacing()
    {
        Assert.Equal("  a  b", TextNormalizer.Normalize("  a  b"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n\t ")]
    public void Empty_or_blank_input_normalises_to_empty_string(string? input)
    {
        Assert.Equal(string.Empty, TextNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("﻿  Chapter 1\t\r\n\r\nText here.  \r\n\r\n")]
    [InlineData("a\rb\r\n\r\n\tc  ")]
    public void Is_idempotent(string input)
    {
        var once = TextNormalizer.Normalize(input);

        Assert.Equal(once, TextNormalizer.Normalize(once));
    }

    [Theory]
    [InlineData("  a \n\t b  c\r\n d ", "a b c d")]
    [InlineData("single", "single")]
    [InlineData("", "")]
    [InlineData(" \n ", "")]
    public void CollapseWhitespace_replaces_runs_with_one_space_and_trims(string input, string expected)
    {
        Assert.Equal(expected, TextNormalizer.CollapseWhitespace(input));
    }
}
