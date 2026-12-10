namespace AdaptiveReader.Core.Usage;

public sealed class ModelPrice
{
    public decimal InputPerMillionTokens { get; set; }

    public decimal OutputPerMillionTokens { get; set; }
}

/// <summary>
/// <c>Providers:Pricing</c>: USD per million tokens by model id (DECISIONS D16). Prices change, so they are
/// configuration, copied from the vendor's price page when a model is chosen; nothing is assumed in code.
/// </summary>
public sealed class PricingOptions
{
    public const string SectionName = "Providers:Pricing";

    public Dictionary<string, ModelPrice> Models { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The price for a model id as the API reports it. A dated snapshot id (<c>some-model-2026-01-15</c>) matches the
    /// configured alias it starts with (<c>some-model</c>); the longest matching key wins.
    /// </summary>
    public ModelPrice? Find(string model)
    {
        if (Models.TryGetValue(model, out var exact))
        {
            return exact;
        }

        return Models
            .Where(p => model.StartsWith(p.Key + "-", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Key.Length)
            .Select(p => p.Value)
            .FirstOrDefault();
    }

    /// <summary>Estimated USD cost, or null when the model has no configured price or token counts are missing.</summary>
    public decimal? Estimate(string model, int? inputTokens, int? outputTokens)
    {
        if (Find(model) is not { } price || inputTokens is null || outputTokens is null)
        {
            return null;
        }

        return Math.Round(
            ((inputTokens.Value * price.InputPerMillionTokens) + (outputTokens.Value * price.OutputPerMillionTokens)) / 1_000_000m,
            6);
    }
}
