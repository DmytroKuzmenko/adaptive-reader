using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Core.Tests;

/// <summary>DECISIONS D16 and MVP_SPEC S16: cost estimates and latency percentiles.</summary>
public class PricingOptionsTests
{
    private static PricingOptions Pricing() => new()
    {
        Models = new(StringComparer.OrdinalIgnoreCase)
        {
            ["model-a"] = new() { InputPerMillionTokens = 0.40m, OutputPerMillionTokens = 1.60m },
            ["model-a-mini"] = new() { InputPerMillionTokens = 0.10m, OutputPerMillionTokens = 0.40m },
        },
    };

    [Fact]
    public void Cost_is_tokens_times_price_per_million()
    {
        // 1,000 × 0.40 / 1M + 500 × 1.60 / 1M = 0.0004 + 0.0008
        Assert.Equal(0.0012m, Pricing().Estimate("model-a", 1000, 500));
    }

    [Theory]
    [InlineData("model-a-2026-01-15", 0.40)]
    [InlineData("model-a-mini-2026-02-01", 0.10)]
    [InlineData("MODEL-A", 0.40)]
    public void A_dated_snapshot_id_uses_the_longest_matching_alias(string model, double inputPrice) =>
        Assert.Equal((decimal)inputPrice, Pricing().Find(model)!.InputPerMillionTokens);

    [Theory]
    [InlineData("model-b")]
    [InlineData("model-ab")]
    public void An_unknown_model_has_no_price(string model) => Assert.Null(Pricing().Estimate(model, 1000, 1000));

    [Fact]
    public void Missing_token_counts_give_no_estimate() => Assert.Null(Pricing().Estimate("model-a", null, 10));

    [Fact]
    public void Costs_are_rounded_to_a_millionth_of_a_dollar() =>
        Assert.Equal(0.000001m, Pricing().Estimate("model-a-mini", 7, 0));
}

public class PercentileTests
{
    [Theory]
    [InlineData(new int[0], 0.5, null)]
    [InlineData(new[] { 100 }, 0.95, 100)]
    [InlineData(new[] { 10, 20, 30, 40 }, 0.5, 20)]
    [InlineData(new[] { 10, 20, 30, 40 }, 0.95, 40)]
    [InlineData(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 }, 0.95, 19)]
    public void Nearest_rank_percentile(int[] sorted, double p, int? expected) =>
        Assert.Equal(expected, AiUsageQuery.Percentile(sorted, p));
}
