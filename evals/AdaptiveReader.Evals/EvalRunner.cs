using System.Diagnostics;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Providers.Explanations;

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
    IReadOnlyList<CaseResult> Results,
    int PlannedCases = 0,
    decimal SpentUsd = 0,
    decimal? LimitUsd = null,
    StopReason Stopped = StopReason.None);

public enum StopReason
{
    None,

    /// <summary>The next call might not fit into what is left of the limit.</summary>
    SpendingLimit,

    /// <summary>A call cost more than its upper bound, so the price table is wrong and the limit cannot be kept.</summary>
    PriceTooLow,

    /// <summary>Several explanations in a row failed: a wrong key, or no provider serves the model with our parameters.</summary>
    ModelFailing,

    /// <summary>Several grades in a row failed.</summary>
    JudgeFailing,
}

/// <summary>
/// Runs every case through the production provider adapter and prompt (not a copy), then the checks and the judge.
/// Sequential on purpose: predictable rate limits, comparable latencies, and an exact spending limit.
/// </summary>
/// <param name="limit">Required for every provider except the fake.</param>
public sealed class EvalRunner(IExplanationProvider provider, IJudge judge, PricingOptions pricing, TextWriter? progress = null, SpendingLimit? limit = null)
{
    /// <summary>A wrong key or a model nobody serves fails every call; there is no point in trying all the cases.</summary>
    public const int MaxFailuresInARow = 3;

    private readonly SpendingLimit _limit = limit ?? new SpendingLimit(null);

    /// <summary>Refuses a paid run without a limit or with an unpriced model, before anything is sent.</summary>
    public static void RequireLimitAndPrices(string providerName, SpendingLimit? limit, PricingOptions pricing, params IEnumerable<string> models)
    {
        if (providerName == FakeExplanationProvider.ProviderName)
        {
            return;
        }

        if (limit?.LimitUsd is not > 0)
        {
            throw new PaidRunRefusedException("A paid run needs a spending limit above zero: --max-cost <USD>.");
        }

        var unpriced = models.Distinct().Where(m => pricing.Find(m) is not { InputPerMillionTokens: > 0, OutputPerMillionTokens: > 0 }).ToList();
        if (unpriced.Count > 0)
        {
            throw new PaidRunRefusedException($"No price for {string.Join(", ", unpriced)}: add it to evals/candidates.json first.");
        }
    }

    public async Task<EvalRun> RunAsync(Dataset dataset, string providerName, string model, CancellationToken ct)
    {
        RequireLimitAndPrices(providerName, limit, pricing, model, judge.Name);
        var started = DateTimeOffset.UtcNow;
        var spentBefore = _limit.SpentUsd;
        var results = new List<CaseResult>();
        var stopped = StopReason.None;
        var failures = 0;
        var judgeFailures = 0;
        foreach (var item in dataset.Cases)
        {
            (var result, stopped) = await RunCaseAsync(item, model, ct);
            if (result is not null)
            {
                results.Add(result);
                progress?.WriteLine($"{results.Count}/{dataset.Cases.Count} {item.Id}: {(result.Passed ? "pass" : "FAIL")}");
                failures = result.Error is null ? 0 : failures + 1;
                judgeFailures = result.Verdict is null ? judgeFailures : result.Verdict.Failed ? judgeFailures + 1 : 0;
            }

            if (stopped == StopReason.None)
            {
                stopped = failures >= MaxFailuresInARow ? StopReason.ModelFailing
                    : judgeFailures >= MaxFailuresInARow ? StopReason.JudgeFailing
                    : StopReason.None;
            }

            if (stopped != StopReason.None)
            {
                progress?.WriteLine($"Stopped: {ReportWriter.Describe(stopped)}.");
                break;
            }
        }

        return new EvalRun(dataset, providerName, model, judge.Name, started, results, dataset.Cases.Count, _limit.SpentUsd - spentBefore, _limit.LimitUsd, stopped);
    }

    private async Task<(CaseResult? Result, StopReason Stopped)> RunCaseAsync(EvalCase item, string model, CancellationToken ct)
    {
        // Zero without a price, which only the fake may lack.
        var attemptBound = pricing.Find(model) is { } price ? CostEstimate.ExplanationAttemptBound(price, item) : 0m;
        if (!_limit.Allows(attemptBound * ChatClientExplanationProvider.MaxAttempts))
        {
            return (null, StopReason.SpendingLimit);
        }

        var watch = Stopwatch.StartNew();
        ExplanationResult? result = null;
        string? error = null;
        var attempts = 1;
        try
        {
            await foreach (var streamed in provider.StreamAsync(item.ToRequest(), ct))
            {
                switch (streamed)
                {
                    case ExplanationStreamItem.Reset:
                        attempts++;
                        break;
                    case ExplanationStreamItem.Completed completed:
                        result = completed.Result;
                        break;
                }
            }
        }
        catch (ExplanationProviderException ex)
        {
            error = ex.InnerException is null ? ex.Message : $"{ex.Message} ({ProviderFailure.Describe(ex)})";
        }

        watch.Stop();

        // Provider-reported cost first (OpenRouter), then the price table (D16, D19). An attempt that failed may have
        // been billed without telling us, so it counts with its upper bound.
        var cost = result is null
            ? null
            : result.CostUsd ?? pricing.Estimate(result.Model, result.InputTokens, result.OutputTokens) ?? pricing.Estimate(model, result.InputTokens, result.OutputTokens);
        _limit.Add((attemptBound * (attempts - 1)) + (cost ?? attemptBound));
        var stopped = cost > attemptBound && attemptBound > 0 ? StopReason.PriceTooLow : StopReason.None;

        var checks = Checks.Run(item, result?.Content);
        JudgeVerdict? verdict = null;
        decimal? judgeCost = null;
        if (result is not null && stopped == StopReason.None)
        {
            var judgeBound = pricing.Find(judge.Name) is { } judgePrice ? CostEstimate.JudgeBound(judgePrice, item, result.Content) : 0m;
            if (_limit.Allows(judgeBound))
            {
                verdict = await judge.GradeAsync(item, result.Content, ct);
                judgeCost = verdict.CostUsd ?? (verdict.Model is { } judgeModel ? pricing.Estimate(judgeModel, verdict.InputTokens, verdict.OutputTokens) : null);
                _limit.Add(judgeCost ?? judgeBound);
                stopped = judgeCost > judgeBound && judgeBound > 0 ? StopReason.PriceTooLow : StopReason.None;
            }
            else
            {
                stopped = StopReason.SpendingLimit;
            }
        }

        return (new CaseResult(item, result, error, checks, verdict, watch.ElapsedMilliseconds, cost, judgeCost), stopped);
    }
}
