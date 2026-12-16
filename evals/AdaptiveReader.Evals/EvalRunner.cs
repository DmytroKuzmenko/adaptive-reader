using System.Diagnostics;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Evals;

public sealed record CaseResult(
    EvalCase Case,
    ExplanationResult? Result,
    string? Error,
    IReadOnlyList<CheckResult> Checks,
    JudgeVerdict? Verdict,
    long LatencyMs,
    decimal? CostUsd,
    decimal? JudgeCostUsd)
{
    public bool Passed => Checks.All(c => c.Passed);
}

public sealed record EvalRun(
    Dataset Dataset,
    string Provider,
    string Model,
    string Judge,
    DateTimeOffset StartedAt,
    IReadOnlyList<CaseResult> Results);

/// <summary>
/// Runs every case through the production provider adapter and prompt (not a copy), then the checks and the judge.
/// Sequential on purpose: predictable rate limits and comparable latencies.
/// </summary>
public sealed class EvalRunner(IExplanationProvider provider, IJudge judge, PricingOptions pricing, TextWriter? progress = null)
{
    public async Task<EvalRun> RunAsync(Dataset dataset, string providerName, string model, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var results = new List<CaseResult>();
        foreach (var item in dataset.Cases)
        {
            results.Add(await RunCaseAsync(item, ct));
            progress?.WriteLine($"{results.Count}/{dataset.Cases.Count} {item.Id}: {(results[^1].Passed ? "pass" : "FAIL")}");
        }

        return new EvalRun(dataset, providerName, model, judge.Name, started, results);
    }

    private async Task<CaseResult> RunCaseAsync(EvalCase item, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        ExplanationResult? result = null;
        string? error = null;
        try
        {
            await foreach (var streamed in provider.StreamAsync(item.ToRequest(), ct))
            {
                if (streamed is ExplanationStreamItem.Completed completed)
                {
                    result = completed.Result;
                }
            }
        }
        catch (ExplanationProviderException ex)
        {
            error = ex.Message;
        }

        watch.Stop();
        var checks = Checks.Run(item, result?.Content);
        JudgeVerdict? verdict = null;
        if (result is not null)
        {
            verdict = await judge.GradeAsync(item, result.Content, ct);
        }

        return new CaseResult(
            item,
            result,
            error,
            checks,
            verdict,
            watch.ElapsedMilliseconds,
            // Provider-reported cost first (OpenRouter), then the price table (D16, D19).
            result is null ? null : result.CostUsd ?? pricing.Estimate(result.Model, result.InputTokens, result.OutputTokens),
            verdict?.CostUsd ?? (verdict?.Model is { } judgeModel ? pricing.Estimate(judgeModel, verdict.InputTokens, verdict.OutputTokens) : null));
    }
}
