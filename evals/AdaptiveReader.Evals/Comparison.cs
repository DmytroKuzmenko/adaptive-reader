using System.Globalization;
using System.Text;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Evals;

public sealed record Comparison(CandidateSet Set, Dataset Dataset, string Provider, DateTimeOffset StartedAt, SpendingLimit Limit, IReadOnlyList<EvalRun> Runs)
{
    public bool Complete => Runs.Count == Set.Candidates.Count && Runs.All(r => r.Stopped == StopReason.None);

    /// <summary>Runs every candidate over the same cases with the same judge, under one spending limit.</summary>
    public static async Task<Comparison> RunAsync(
        CandidateSet set,
        Dataset dataset,
        string providerName,
        Func<string, IExplanationProvider> createProvider,
        IJudge judge,
        PricingOptions pricing,
        SpendingLimit limit,
        TextWriter? progress,
        CancellationToken ct)
    {
        // All prices first: an unpriced last model must not be discovered after paying for the others.
        EvalRunner.RequireLimitAndPrices(providerName, limit, pricing, [.. set.Candidates, judge.Name]);
        var started = DateTimeOffset.UtcNow;
        var runs = new List<EvalRun>();
        foreach (var model in set.Candidates)
        {
            progress?.WriteLine($"== {model}");
            var run = await new EvalRunner(createProvider(model), judge, pricing, progress, limit).RunAsync(dataset, providerName, model, ct);
            runs.Add(run);

            // A model that fails says nothing about the next one; the other reasons do.
            if (run.Stopped is not (StopReason.None or StopReason.ModelFailing))
            {
                break;
            }
        }

        return new Comparison(set, dataset, providerName, started, limit, runs);
    }
}

/// <summary>Renders a <see cref="Comparison"/>; the shape is documented in <c>evals/reports/TEMPLATE.md</c> and tested against it.</summary>
public static class ComparisonWriter
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>What the run will probably cost, printed before it starts and repeated in the report.</summary>
    public static string Plan(CandidateSet set, Dataset dataset)
    {
        var judge = CostEstimate.ExpectedJudge(Price(set, set.Judge), dataset.Cases);
        var text = new StringBuilder();
        text.AppendLine(Invariant, $"| Model | USD per 1M tokens, in / out | Expected explanations, {dataset.Cases.Count} cases | Expected judge | Expected total | Price read from |");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var model in set.Candidates)
        {
            var explanations = CostEstimate.ExpectedExplanations(Price(set, model), dataset.Cases);
            text.AppendLine(Invariant, $"| {model} | {Rates(set, model)} | {ReportWriter.Usd(explanations)} | {ReportWriter.Usd(judge)} | {ReportWriter.Usd(explanations + judge)} | {Sources(set, model)} |");
        }

        text.AppendLine(Invariant, $"| Judge: {set.Judge} | {Rates(set, set.Judge)} | – | – | – | {Sources(set, set.Judge)} |");
        var total = set.Candidates.Sum(m => CostEstimate.ExpectedExplanations(Price(set, m), dataset.Cases) + judge);
        text.AppendLine();
        text.AppendLine(Invariant, $"Expected for the whole comparison: {ReportWriter.Usd(total)}. Prices read on {set.PricesCheckedOn:yyyy-MM-dd}.");
        return text.ToString();
    }

    public static string Render(Comparison comparison)
    {
        var set = comparison.Set;
        var text = new StringBuilder();
        text.AppendLine("# Explanation model comparison");
        text.AppendLine();
        if (comparison.Provider == FakeExplanationProvider.ProviderName)
        {
            text.AppendLine("> Fake provider: no model was called and nothing was paid. Answers, scores and costs are placeholders.");
            text.AppendLine();
        }

        text.AppendLine("| Setting | Value |");
        text.AppendLine("|---|---|");
        text.AppendLine(Invariant, $"| Date (UTC) | {comparison.StartedAt:yyyy-MM-dd HH:mm} |");
        text.AppendLine(Invariant, $"| Provider | {comparison.Provider} |");
        text.AppendLine(Invariant, $"| Prompt version | {ExplanationPrompts.Version} |");
        text.AppendLine(Invariant, $"| Judge | {set.Judge} ({ChatJudge.PromptVersion}) |");
        text.AppendLine(Invariant, $"| Dataset | `{Path.GetFileName(comparison.Dataset.Path)}`, {comparison.Dataset.Cases.Count} cases, sha256 `{comparison.Dataset.Sha256[..12]}` |");
        text.AppendLine(Invariant, $"| Counted as spent / limit | {ReportWriter.Usd(comparison.Limit.SpentUsd)} / {(comparison.Limit.LimitUsd is { } limit ? ReportWriter.Usd(limit) : "none")} |");
        text.AppendLine(Invariant, $"| Complete | {(comparison.Complete ? "yes" : "**no**: the models did not run on the same cases, do not compare their totals")} |");
        text.AppendLine();
        text.AppendLine("## Prices and expected cost");
        text.AppendLine();
        text.Append(Plan(set, comparison.Dataset));
        text.AppendLine();
        text.AppendLine("## Results");
        text.AppendLine();
        text.AppendLine("| Model | Cases run | Pass every check | Mean judge (1–5) | Latency p50 / p95 | Cost, explanations / judge |");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var model in set.Candidates)
        {
            if (comparison.Runs.FirstOrDefault(r => r.Model == model) is not { } run)
            {
                text.AppendLine(Invariant, $"| {model} | not run | – | – | – | – |");
                continue;
            }

            var ok = run.Results.Where(r => r.Result is not null).ToList();
            text.AppendLine(Invariant, $"| {model} | {ReportWriter.Progress(run)} | {ReportWriter.Ratio(run.Results.Count(r => r.Passed), run.Results.Count)} | {ReportWriter.MeanScore(run.Results)} | {ReportWriter.Latency(run.Results, 0.50)} / {ReportWriter.Latency(run.Results, 0.95)} | {ReportWriter.Cost(ok.Select(r => r.CostUsd))} / {ReportWriter.JudgeCost(ok)} |");
        }

        text.AppendLine();
        text.AppendLine("## Decision");
        text.AppendLine();
        text.AppendLine("Not made by the harness. The owner writes the chosen model and the reason here.");
        foreach (var run in comparison.Runs)
        {
            text.AppendLine();
            text.Append(ReportWriter.Render(run, level: 2));
        }

        return text.ToString();
    }

    private static ModelPrice Price(CandidateSet set, string model) => set.Prices.TryGetValue(model, out var price)
        ? new ModelPrice { InputPerMillionTokens = price.InputPerMillionTokens, OutputPerMillionTokens = price.OutputPerMillionTokens }
        : throw new PaidRunRefusedException($"No price for {model}: add it to evals/candidates.json first.");

    private static string Rates(CandidateSet set, string model) =>
        string.Create(Invariant, $"${Price(set, model).InputPerMillionTokens:0.00##} / ${Price(set, model).OutputPerMillionTokens:0.00##}");

    private static string Sources(CandidateSet set, string model) =>
        string.Join(", ", set.Prices[model].Sources.Select(s => $"[{new Uri(s).Host}]({s})"));
}
