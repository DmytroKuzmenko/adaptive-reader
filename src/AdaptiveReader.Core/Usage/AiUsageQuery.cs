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
        var explanations = await db.GeneratedExplanations
            .AsNoTracking()
            .Where(e => e.UserId == userId && e.CreatedAt >= monthStart && e.CreatedAt < monthEnd)
            .Select(e => new Call(e.Model, e.InputTokens ?? 0, e.OutputTokens ?? 0, e.EstimatedCostUsd, e.LatencyMs))
            .ToListAsync(ct);
        // Speech is billed by audio, which the provider does not report per call: characters go into the input column
        // and the cost stays unknown, which marks the month's total as incomplete (S16).
        var speech = await db.AudioClips
            .AsNoTracking()
            .Where(c => c.CreatedByUserId == userId && c.CreatedAt >= monthStart && c.CreatedAt < monthEnd)
            .Select(c => new Call(c.Model, c.Text.Length, 0, null, c.LatencyMs))
            .ToListAsync(ct);
        var hits = await db.AiCacheHits
            .AsNoTracking()
            .Where(h => h.UserId == userId && h.OccurredAt >= monthStart && h.OccurredAt < monthEnd)
            .GroupBy(h => new { h.Feature, h.Model })
            .Select(g => new { g.Key.Feature, g.Key.Model, Count = g.Count() })
            .ToListAsync(ct);

        return Rows("explanations", explanations, hits.Where(h => h.Feature == "explanations").ToDictionary(h => h.Model, h => h.Count))
            .Concat(Rows("speech", speech, hits.Where(h => h.Feature == "speech").ToDictionary(h => h.Model, h => h.Count)))
            .ToList();
    }

    private sealed record Call(string Model, int Input, int Output, decimal? Cost, int LatencyMs);

    // A month is at most a few thousand calls for one reader: percentiles are computed here, not in SQL.
    private static IEnumerable<AiUsageRow> Rows(string feature, List<Call> calls, Dictionary<string, int> hits) =>
        calls.Select(c => c.Model)
            .Concat(hits.Keys)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(model =>
            {
                var rows = calls.Where(c => c.Model == model).ToList();
                var latencies = rows.Select(r => r.LatencyMs).Order().ToList();
                return new AiUsageRow(
                    feature,
                    model,
                    rows.Count,
                    hits.GetValueOrDefault(model),
                    rows.Sum(r => (long)r.Input),
                    rows.Sum(r => (long)r.Output),
                    rows.Sum(r => r.Cost ?? 0m),
                    rows.All(r => r.Cost is not null),
                    Percentile(latencies, 0.50),
                    Percentile(latencies, 0.95));
            });

    /// <summary>Nearest-rank percentile of sorted values; null for no values.</summary>
    public static int? Percentile(IReadOnlyList<int> sorted, double p) =>
        sorted.Count == 0 ? null : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
}
