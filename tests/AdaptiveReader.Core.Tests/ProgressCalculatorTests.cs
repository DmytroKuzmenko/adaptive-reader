using AdaptiveReader.Core.Reading;

namespace AdaptiveReader.Core.Tests;

public sealed class ProgressCalculatorTests
{
    [Theory]
    [InlineData(0, 0, 10, 10)] // first sentence of ten
    [InlineData(0, 9, 10, 100)] // last sentence reached
    [InlineData(4, 0, 10, 50)] // first sentence of the second section
    [InlineData(4, 2, 10, 70)]
    [InlineData(0, 0, 3, 33)] // floor, not round
    [InlineData(0, 1, 3, 66)]
    [InlineData(0, 2, 3, 100)]
    [InlineData(0, 0, 1, 100)] // single-sentence document
    public void Percent_is_the_floor_of_the_share_of_sentences_reached(int before, int order, int total, int expected) =>
        Assert.Equal(expected, ProgressCalculator.Percent(before, order, total));

    [Fact]
    public void Percent_spans_sections_by_counting_earlier_sentences()
    {
        // Sections of 3, 5 and 2 sentences; third sentence of the second section: 3 + 2 + 1 = 6 of 10.
        Assert.Equal(60, ProgressCalculator.Percent(sentencesInEarlierSections: 3, sentenceOrder: 2, totalSentences: 10));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(5, 5, -1)]
    public void Percent_is_zero_without_sentences(int before, int order, int total) =>
        Assert.Equal(0, ProgressCalculator.Percent(before, order, total));

    [Fact]
    public void Percent_never_exceeds_100()
    {
        Assert.Equal(100, ProgressCalculator.Percent(10, 10, 10));
    }
}
