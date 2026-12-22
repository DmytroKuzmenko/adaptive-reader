using AdaptiveReader.Core.Vocabulary;

namespace AdaptiveReader.Core.Tests;

/// <summary>MVP_SPEC S10: headword identity and validity.</summary>
public class HeadwordNormalizerTests
{
    [Theory]
    [InlineData("Haus", "haus")]
    [InlineData("  Haus  ", "haus")]
    [InlineData("zur\tSchule \n gehen", "zur schule gehen")]
    [InlineData("ÄRGER", "ärger")]
    [InlineData("STRASSE", "strasse")]
    [InlineData("Straße", "straße")]
    public void Normalize_trims_collapses_whitespace_and_lowercases_invariantly(string input, string expected) =>
        Assert.Equal(expected, HeadwordNormalizer.Normalize(input));

    [Fact]
    public void Clean_keeps_the_casing_for_display() =>
        Assert.Equal("Zur Schule gehen", HeadwordNormalizer.Clean("  Zur   Schule\ngehen "));

    [Theory]
    [InlineData("Haus", true)]
    [InlineData("don't", true)]
    [InlineData("3D-Drucker", true)]
    [InlineData("", false)]
    [InlineData("1990", false)]
    [InlineData("—", false)]
    public void Headword_needs_a_letter(string value, bool valid) =>
        Assert.Equal(valid, HeadwordNormalizer.IsValidHeadword(HeadwordNormalizer.Clean(value)));

    [Fact]
    public void Headword_is_at_most_100_characters()
    {
        Assert.True(HeadwordNormalizer.IsValidHeadword(new string('a', 100)));
        Assert.False(HeadwordNormalizer.IsValidHeadword(new string('a', 101)));
    }
}
