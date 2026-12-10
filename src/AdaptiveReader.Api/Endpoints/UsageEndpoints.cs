using System.Globalization;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Core.Users;

namespace AdaptiveReader.Api.Endpoints;

public sealed record AiUsageItemResponse(
    string Feature,
    string Model,
    int ProviderCalls,
    int CacheHits,
    long InputTokens,
    long OutputTokens,
    decimal? EstimatedCostUsd,
    int? LatencyP50Ms,
    int? LatencyP95Ms);

/// <param name="CostComplete">False when some calls used a model without a configured price; the total is then a lower bound.</param>
public sealed record AiUsageResponse(string Month, IReadOnlyList<AiUsageItemResponse> Items, decimal EstimatedCostUsd, bool CostComplete);

public static class UsageEndpoints
{
    public static IEndpointRouteBuilder MapUsageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/me/ai-usage", GetAiUsage)
            .WithName("GetAiUsage")
            .WithTags("Me")
            .Produces<AiUsageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return app;
    }

    /// <summary>MVP_SPEC S16. <c>month</c> is <c>YYYY-MM</c> in UTC; default the current month.</summary>
    private static async Task<IResult> GetAiUsage(string? month, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        DateTimeOffset start;
        if (string.IsNullOrWhiteSpace(month))
        {
            var now = DateTimeOffset.UtcNow;
            start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        }
        else if (DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            start = new DateTimeOffset(parsed.Year, parsed.Month, 1, 0, 0, 0, TimeSpan.Zero);
        }
        else
        {
            return Problems.BadRequest("Month must be YYYY-MM.", ErrorCodes.InvalidMonth);
        }

        var rows = await AiUsageQuery.GetAsync(db, user.Id, start, ct);
        return Results.Ok(new AiUsageResponse(
            start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            rows.Select(r => new AiUsageItemResponse(
                r.Feature, r.Model, r.ProviderCalls, r.CacheHits, r.InputTokens, r.OutputTokens,
                r.CostComplete ? r.EstimatedCostUsd : null,
                r.LatencyP50Ms, r.LatencyP95Ms)).ToList(),
            rows.Sum(r => r.EstimatedCostUsd ?? 0m),
            rows.All(r => r.CostComplete)));
    }
}
