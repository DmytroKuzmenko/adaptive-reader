using System.Globalization;
using System.Text;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Evals;

/// <summary>Renders an <see cref="EvalRun"/> as the Markdown report committed to <c>evals/reports/</c> (DECISIONS D17).</summary>
public static class ReportWriter
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <param name="level">Heading level of the title: 1 alone, 2 inside a comparison.</param>
    public static string Render(EvalRun run, int level = 1)
    {
        var title = new string('#', level);
        var results = run.Results;
        var ok = results.Where(r => r.Result is not null).ToList();
        var text = new StringBuilder();
        text.AppendLine(Invariant, $"{title} Explanation evaluation: {run.Model}");
        text.AppendLine();
        text.AppendLine("| Setting | Value |");
        text.AppendLine("|---|---|");
        text.AppendLine(Invariant, $"| Date (UTC) | {run.StartedAt:yyyy-MM-dd HH:mm} |");
        text.AppendLine(Invariant, $"| Provider / model | {run.Provider} / {Models(ok, run.Model)} |");
        text.AppendLine(Invariant, $"| Prompt version | {ExplanationPrompts.Version} |");
        text.AppendLine(Invariant, $"| Judge | {run.Judge} ({ChatJudge.PromptVersion}) |");
        text.AppendLine(Invariant, $"| Dataset | `{Path.GetFileName(run.Dataset.Path)}`, {results.Count} cases, sha256 `{run.Dataset.Sha256[..12]}` |");
        text.AppendLine(Invariant, $"| Cases run | {Progress(run)} |");
        text.AppendLine(Invariant, $"| Counted as spent / limit | {Usd(run.SpentUsd)} / {(run.LimitUsd is { } limit ? Usd(limit) : "none")} |");
        text.AppendLine();

        text.AppendLine(Invariant, $"{title}# Summary");
        text.AppendLine();
        text.AppendLine("| Metric | Value |");
        text.AppendLine("|---|---|");
        text.AppendLine(Invariant, $"| Cases passing every deterministic check | {Ratio(results.Count(r => r.Passed), results.Count)} |");
        foreach (var check in new[] { Checks.Schema, Checks.Headword, Checks.PartOfSpeech, Checks.ExplanationLanguage, Checks.ParaphraseLanguage })
        {
            var applicable = results.Select(r => r.Checks.FirstOrDefault(c => c.Name == check)).OfType<CheckResult>().ToList();
            if (applicable.Count > 0)
            {
                text.AppendLine(Invariant, $"| {Capitalize(check)} | {Ratio(applicable.Count(c => c.Passed), applicable.Count)} |");
            }
        }

        text.AppendLine(Invariant, $"| Mean judge score (1–5) | {MeanScore(results)} |");
        text.AppendLine(Invariant, $"| Latency p50 / p95 | {Latency(results, 0.50)} / {Latency(results, 0.95)} |");
        text.AppendLine(Invariant, $"| Tokens in / out | {ok.Sum(r => r.Result!.InputTokens ?? 0):N0} / {ok.Sum(r => r.Result!.OutputTokens ?? 0):N0} |");
        text.AppendLine(Invariant, $"| Estimated cost (explanations / judge) | {Cost(ok.Select(r => r.CostUsd))} / {JudgeCost(ok)} |");
        text.AppendLine(Invariant, $"| Provider failures | {results.Count(r => r.Error is not null)} |");
        text.AppendLine();

        text.AppendLine(Invariant, $"{title}# By language and kind");
        text.AppendLine();
        text.AppendLine("| Group | Cases | Pass | Mean judge |");
        text.AppendLine("|---|---|---|---|");
        foreach (var group in results.GroupBy(r => $"{r.Case.Language} {r.Case.ExplanationKind.ToString().ToLowerInvariant()}").OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var items = group.ToList();
            text.AppendLine(Invariant, $"| {group.Key} | {items.Count} | {Ratio(items.Count(r => r.Passed), items.Count)} | {MeanScore(items)} |");
        }

        text.AppendLine();
        text.AppendLine(Invariant, $"{title}# Cases that need attention");
        text.AppendLine();
        var worst = results
            .Where(r => !r.Passed || r.Verdict?.Score is <= 3)
            .OrderBy(r => r.Passed)
            .ThenBy(r => r.Verdict?.Score ?? 0)
            .ThenBy(r => r.Case.Id, StringComparer.Ordinal)
            .Take(15)
            .ToList();
        if (worst.Count == 0)
        {
            text.AppendLine(results.Count == 0 ? "No case was run." : "None: every case passed and scored at least 4.");
        }
        else
        {
            text.AppendLine("| Case | Selection | Failed checks | Judge | Output |");
            text.AppendLine("|---|---|---|---|---|");
            foreach (var r in worst)
            {
                var failed = string.Join("; ", r.Checks.Where(c => !c.Passed).Select(c => c.Detail is null ? c.Name : $"{c.Name}: {c.Detail}"));
                var output = r.Result is null
                    ? $"error: {r.Error}"
                    : $"{r.Result.Content.Headword ?? "–"} · {r.Result.Content.Translation}";
                var judge = r.Verdict is null ? "–" : $"{r.Verdict.Score?.ToString(Invariant) ?? "?"} {r.Verdict.Reason}";
                text.AppendLine(Invariant, $"| {r.Case.Id} | {Cell(r.Case.SelectedText)} | {Cell(failed.Length == 0 ? "–" : failed)} | {Cell(judge)} | {Cell(output)} |");
            }
        }

        text.AppendLine();
        text.AppendLine("Deterministic checks decide pass or fail; the judge score is a second opinion from a model and is not ground truth (DECISIONS D17).");
        return text.ToString();
    }

    public static string Describe(StopReason reason) => reason switch
    {
        StopReason.None => "finished",
        StopReason.SpendingLimit => "the spending limit does not cover the next call",
        StopReason.PriceTooLow => "a call cost more than its price allows, check evals/candidates.json",
        StopReason.ModelFailing => $"{EvalRunner.MaxFailuresInARow} explanations in a row failed",
        StopReason.JudgeFailing => $"{EvalRunner.MaxFailuresInARow} judge calls in a row failed",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    internal static string Progress(EvalRun run)
    {
        var count = string.Create(Invariant, $"{run.Results.Count} of {Math.Max(run.PlannedCases, run.Results.Count)}");
        return run.Stopped == StopReason.None ? count : $"{count}, **stopped**: {Describe(run.Stopped)}";
    }

    internal static string Usd(decimal value) => string.Create(Invariant, $"${value:0.0000}");

    private static string Models(List<CaseResult> ok, string configured)
    {
        var reported = ok.Select(r => r.Result!.Model).Distinct().ToList();
        return reported.Count == 0 ? configured : string.Join(", ", reported);
    }

    internal static string Ratio(int passed, int total) =>
        total == 0 ? "–" : string.Create(Invariant, $"{passed}/{total} ({100.0 * passed / total:0}%)");

    internal static string MeanScore(IEnumerable<CaseResult> results)
    {
        var scores = results.Select(r => r.Verdict?.Score).OfType<int>().ToList();
        return scores.Count == 0 ? "–" : scores.Average().ToString("0.00", Invariant);
    }

    internal static string Latency(IReadOnlyList<CaseResult> results, double p)
    {
        var sorted = results.Select(r => (int)Math.Min(r.LatencyMs, int.MaxValue)).Order().ToList();
        return AiUsageQuery.Percentile(sorted, p) is { } ms ? string.Create(Invariant, $"{ms:N0} ms") : "–";
    }

    /// <summary>Only cases the judge was asked about: a run can stop between an answer and its grade.</summary>
    internal static string JudgeCost(IEnumerable<CaseResult> results) => Cost(results.Where(r => r.Verdict is not null).Select(r => r.JudgeCostUsd));

    /// <summary>The sum of the known values, and how many are missing.</summary>
    internal static string Cost(IEnumerable<decimal?> values)
    {
        var list = values.ToList();
        if (list.Count == 0)
        {
            return "–";
        }

        var known = list.OfType<decimal>().ToList();
        return known.Count == 0
            ? "unknown (no price configured)"
            : known.Count == list.Count ? Usd(known.Sum()) : string.Create(Invariant, $"{Usd(known.Sum())} + {list.Count - known.Count} calls of unknown cost");
    }

    private static string Capitalize(string value) => char.ToUpperInvariant(value[0]) + value[1..];

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
