using AdaptiveReader.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Core.Usage;

public sealed record AiUsageRow(
    string Feature,
    string Model,
    int ProviderCalls,
    int CacheHits,
    long InputTokens,
    long OutputTokens,
    decimal? EstimatedCostUsd,
    bool CostComplete,
    int? LatencyP50Ms,
    int? LatencyP95Ms);

/// <summary>MVP_SPEC S16: a month of AI usage for one user, by feature and model.</summary>
public static class AiUsageQuery
{
    public static async Task<IReadOnlyList<AiUsageRow>> GetAsync(AppDbContext db, Guid userId, DateTimeOffset monthStart, CancellationToken ct)
    {
        var monthEnd = monthStart.AddMonths(1);
        var generations = await db.GeneratedExplanations
            .AsNoTracking()
            .Where(e => e.UserId == userId && e.CreatedAt >= monthStart && e.CreatedAt < monthEnd)
            .Select(e => new { e.Model, e.InputTokens, e.OutputTokens, e.EstimatedCostUsd, e.LatencyMs })
            .ToListAsync(ct);
        var hits = await db.AiCacheHits
            .AsNoTracking()
            .Where(h => h.UserId == userId && h.Feature == "explanations" && h.OccurredAt >= monthStart && h.OccurredAt < monthEnd)
            .GroupBy(h => h.Model)
            .Select(g => new { Model = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Model, g => g.Count, ct);

        // A month is at most a few thousand rows for one reader: percentiles are computed here, not in SQL.
        return generations
            .Select(g => g.Model)
            .Concat(hits.Keys)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(model =>
            {
                var rows = generations.Where(g => g.Model == model).ToList();
                var latencies = rows.Select(r => r.LatencyMs).Order().ToList();
                return new AiUsageRow(
                    "explanations",
                    model,
                    rows.Count,
                    hits.GetValueOrDefault(model),
                    rows.Sum(r => (long)(r.InputTokens ?? 0)),
                    rows.Sum(r => (long)(r.OutputTokens ?? 0)),
                    rows.Count == 0 ? 0m : rows.Sum(r => r.EstimatedCostUsd ?? 0m),
                    rows.All(r => r.EstimatedCostUsd is not null),
                    Percentile(latencies, 0.50),
                    Percentile(latencies, 0.95));
            })
            .ToList();
    }

    /// <summary>Nearest-rank percentile of sorted values; null for no values.</summary>
    public static int? Percentile(IReadOnlyList<int> sorted, double p) =>
        sorted.Count == 0 ? null : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
}
