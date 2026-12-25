using System.Text.Json;
using System.Text.Json.Serialization;
using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Evals;

/// <param name="Sources">Where the price was read: the vendor's page and the OpenRouter page.</param>
public sealed record CandidatePrice(decimal InputPerMillionTokens, decimal OutputPerMillionTokens, IReadOnlyList<string> Sources);

/// <summary>
/// <c>evals/candidates.json</c>: the models to compare, one judge for all of them, and their prices with the date and
/// the page they were read from.
/// </summary>
public sealed record CandidateSet(
    DateOnly PricesCheckedOn,
    string Judge,
    IReadOnlyList<string> Candidates,
    IReadOnlyDictionary<string, CandidatePrice> Prices)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static CandidateSet Load(string path) =>
        JsonSerializer.Deserialize<CandidateSet>(File.ReadAllText(path), Json)
        ?? throw new InvalidDataException($"{path} is empty.");

    /// <summary>Adds these prices to the application's table; the ones here win.</summary>
    public void AddPricesTo(PricingOptions pricing)
    {
        foreach (var (model, price) in Prices)
        {
            pricing.Models[model] = new ModelPrice
            {
                InputPerMillionTokens = price.InputPerMillionTokens,
                OutputPerMillionTokens = price.OutputPerMillionTokens,
            };
        }
    }
}
