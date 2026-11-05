using AdaptiveReader.Core.Users;

namespace AdaptiveReader.Core.Tests;

public class ExplanationLanguageTests
{
    [Theory]
    [InlineData("en", "en")]
    [InlineData("uk", "uk")]
    [InlineData("DE", "de")]
    [InlineData("  ru ", "ru")]
    [InlineData("pt-BR", "pt-br")]
    [InlineData("zh-Hans-CN", "zh-hans-cn")]
    [InlineData("fil", "fil")]
    public void Valid_tags_are_trimmed_and_lower_cased(string input, string expected)
    {
        Assert.True(ExplanationLanguage.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("e")]
    [InlineData("1a")]
    [InlineData("en_US")]
    [InlineData("en-")]
    [InlineData("-en")]
    [InlineData("en--us")]
    [InlineData("en us")]
    [InlineData("englisch")]
    [InlineData("abcd")]
    [InlineData("pt-brasilien")]
    [InlineData("zh-hans-cn-x")]
    [InlineData("en-us-posix-")]
    [InlineData("ру")]
    public void Invalid_tags_are_rejected(string? input)
    {
        Assert.False(ExplanationLanguage.TryNormalize(input, out var normalized));
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void Tags_longer_than_ten_characters_are_rejected()
    {
        Assert.True(ExplanationLanguage.TryNormalize("zh-hans-cn", out _)); // exactly 10
        Assert.False(ExplanationLanguage.TryNormalize("zh-hans-cna", out _)); // 11
    }
}

public class FeatureAvailabilityTests
{
    [Theory]
    [InlineData(null, false, false)]
    [InlineData(null, true, false)]
    [InlineData("", true, false)]
    [InlineData("  ", false, false)]
    [InlineData("Fake", true, true)]
    [InlineData("fake", true, true)]
    [InlineData("Fake", false, false)]
    [InlineData(" FAKE ", false, false)]
    [InlineData("OpenAi", false, true)]
    [InlineData("OpenAi", true, true)]
    public void A_feature_needs_a_provider_and_a_fake_only_counts_in_development(string? provider, bool development, bool expected)
    {
        Assert.Equal(expected, FeatureAvailability.IsAvailable(provider, development));
    }
}
