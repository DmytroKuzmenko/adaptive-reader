using System.Globalization;
using System.Text;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Evals;

/// <summary>Renders an <see cref="EvalRun"/> as the Markdown report committed to <c>evals/reports/</c> (DECISIONS D17).</summary>
public static class ReportWriter
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Render(EvalRun run)
    {
        var results = run.Results;
        var ok = results.Where(r => r.Result is not null).ToList();
        var text = new StringBuilder();
        text.AppendLine(Invariant, $"# Explanation evaluation: {run.Model}");
        text.AppendLine();
        text.AppendLine("| Setting | Value |");
        text.AppendLine("|---|---|");
        text.AppendLine(Invariant, $"| Date (UTC) | {run.StartedAt:yyyy-MM-dd HH:mm} |");
        text.AppendLine(Invariant, $"| Provider / model | {run.Provider} / {Models(ok, run.Model)} |");
        text.AppendLine(Invariant, $"| Prompt version | {ExplanationPrompts.Version} |");
        text.AppendLine(Invariant, $"| Judge | {run.Judge} ({ChatJudge.PromptVersion}) |");
        text.AppendLine(Invariant, $"| Dataset | `{Path.GetFileName(run.Dataset.Path)}`, {results.Count} cases, sha256 `{run.Dataset.Sha256[..12]}` |");
        text.AppendLine();

        text.AppendLine("## Summary");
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
        text.AppendLine(Invariant, $"| Estimated cost (explanations / judge) | {Cost(ok.Select(r => r.CostUsd))} / {Cost(ok.Select(r => r.JudgeCostUsd))} |");
        text.AppendLine(Invariant, $"| Provider failures | {results.Count(r => r.Error is not null)} |");
        text.AppendLine();

        text.AppendLine("## By language and kind");
        text.AppendLine();
        text.AppendLine("| Group | Cases | Pass | Mean judge |");
        text.AppendLine("|---|---|---|---|");
        foreach (var group in results.GroupBy(r => $"{r.Case.Language} {r.Case.ExplanationKind.ToString().ToLowerInvariant()}").OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var items = group.ToList();
            text.AppendLine(Invariant, $"| {group.Key} | {items.Count} | {Ratio(items.Count(r => r.Passed), items.Count)} | {MeanScore(items)} |");
        }

        text.AppendLine();
        text.AppendLine("## Cases that need attention");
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
            text.AppendLine("None: every case passed and scored at least 4.");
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

    private static string Models(List<CaseResult> ok, string configured)
    {
        var reported = ok.Select(r => r.Result!.Model).Distinct().ToList();
        return reported.Count == 0 ? configured : string.Join(", ", reported);
    }

    private static string Ratio(int passed, int total) =>
        total == 0 ? "–" : string.Create(Invariant, $"{passed}/{total} ({100.0 * passed / total:0}%)");

    private static string MeanScore(IEnumerable<CaseResult> results)
    {
        var scores = results.Select(r => r.Verdict?.Score).OfType<int>().ToList();
        return scores.Count == 0 ? "–" : scores.Average().ToString("0.00", Invariant);
    }

    private static string Latency(IReadOnlyList<CaseResult> results, double p)
    {
        var sorted = results.Select(r => (int)Math.Min(r.LatencyMs, int.MaxValue)).Order().ToList();
        return AiUsageQuery.Percentile(sorted, p) is { } ms ? string.Create(Invariant, $"{ms:N0} ms") : "–";
    }

    /// <summary>A sum when every value is known; otherwise the reason why not (no configured price).</summary>
    private static string Cost(IEnumerable<decimal?> values)
    {
        var list = values.ToList();
        if (list.Count == 0)
        {
            return "–";
        }

        return list.Any(v => v is null)
            ? "unknown (no price configured)"
            : string.Create(Invariant, $"${list.Sum(v => v!.Value):0.0000}");
    }

    private static string Capitalize(string value) => char.ToUpperInvariant(value[0]) + value[1..];

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
