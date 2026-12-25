using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Providers.Explanations;
using Microsoft.Extensions.AI;

namespace AdaptiveReader.Evals.Tests;

/// <summary>The spending limit, prices, and the comparison of candidates. Nothing here reaches a provider.</summary>
public class SpendingTests
{
    private const string Model = "vendor/model";
    private const string JudgeModel = "vendor/judge";

    private static readonly string Root = FindRoot();
    private static readonly Dataset Full = Dataset.Load(Path.Combine(Root, "evals/datasets/explanations.jsonl"));
    private static readonly CandidateSet Candidates = CandidateSet.Load(Path.Combine(Root, "evals/candidates.json"));

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AdaptiveReader.sln")))
        {
            directory = directory.Parent;
        }

        return directory!.FullName;
    }

    private static PricingOptions Prices(params string[] models)
    {
        var pricing = new PricingOptions();
        foreach (var model in models)
        {
            pricing.Models[model] = new ModelPrice { InputPerMillionTokens = 1, OutputPerMillionTokens = 5 };
        }

        return pricing;
    }

    private static decimal AttemptBound(EvalCase item) => CostEstimate.ExplanationAttemptBound(Prices(Model).Find(Model)!, item);

    /// <summary>A provider that behaves like the paid adapter, with a chosen cost, retries, and failures.</summary>
    private sealed class StubProvider(decimal? cost = 0.001m, bool retries = false, bool fails = false) : IExplanationProvider
    {
        public int Calls { get; private set; }

        public async IAsyncEnumerable<ExplanationStreamItem> StreamAsync(ExplanationRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Calls++;
            await Task.Yield();
            if (retries || fails)
            {
                yield return new ExplanationStreamItem.Reset();
            }

            if (fails)
            {
                throw new ExplanationProviderException("No valid explanation after 2 attempts.");
            }

            var content = new ExplanationContent(request.SelectedText, "x", "verb", "x", "x", null, null);
            yield return new ExplanationStreamItem.Completed(new ExplanationResult(content, "openrouter", Model, null, null, cost));
        }
    }

    private sealed class StubJudge(decimal? cost = 0.001m, bool fails = false) : IJudge
    {
        public int Calls { get; private set; }

        public string Name => JudgeModel;

        public Task<JudgeVerdict> GradeAsync(EvalCase item, ExplanationContent content, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(fails ? new JudgeVerdict(null, "judge call failed (HTTP 500)", Failed: true) : new JudgeVerdict(5, "ok", CostUsd: cost));
        }
    }

    private static Task<EvalRun> Run(IExplanationProvider provider, IJudge judge, SpendingLimit? limit, PricingOptions? pricing = null) =>
        new EvalRunner(provider, judge, pricing ?? Prices(Model, JudgeModel), limit: limit).RunAsync(Full, "openrouter", Model, CancellationToken.None);

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.02)]
    public async Task A_run_stops_before_it_can_cross_the_limit(double limitUsd)
    {
        var limit = new SpendingLimit((decimal)limitUsd);
        var provider = new StubProvider();

        var run = await Run(provider, new StubJudge(), limit);

        Assert.Equal(StopReason.SpendingLimit, run.Stopped);
        Assert.InRange(run.Results.Count, 1, Full.Cases.Count - 1);
        Assert.Equal(run.Results.Count, provider.Calls);
        Assert.True(limit.SpentUsd <= limit.LimitUsd);
        Assert.Contains($"| Cases run | {run.Results.Count} of 44, **stopped**: the spending limit does not cover the next call |", ReportWriter.Render(run));
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_limit_does_not_cover_the_first_call_with_its_retry()
    {
        var provider = new StubProvider();

        var run = await Run(provider, new StubJudge(), new SpendingLimit((AttemptBound(Full.Cases[0]) * 2) - 0.000001m));

        Assert.Equal((0, StopReason.SpendingLimit), (provider.Calls, run.Stopped));
        Assert.Contains("No case was run.", ReportWriter.Render(run));
    }

    [Fact]
    public async Task The_judge_is_not_called_when_the_rest_of_the_limit_does_not_cover_it()
    {
        var judge = new StubJudge();
        var twoAttempts = AttemptBound(Full.Cases[0]) * 2;

        // The first attempt failed and the second is reported at the full bound: nothing is left for the judge.
        var run = await Run(new StubProvider(cost: twoAttempts / 2, retries: true), judge, new SpendingLimit(twoAttempts));

        Assert.Equal((0, StopReason.SpendingLimit, 1), (judge.Calls, run.Stopped, run.Results.Count));
        Assert.Equal(twoAttempts, run.SpentUsd);
    }

    [Fact]
    public async Task Attempts_of_unknown_cost_count_with_their_upper_bound()
    {
        var limit = new SpendingLimit(100);

        var run = await Run(new StubProvider(fails: true), new StubJudge(), limit);

        Assert.Equal((StopReason.ModelFailing, EvalRunner.MaxFailuresInARow), (run.Stopped, run.Results.Count));
        Assert.Equal(Full.Cases.Take(EvalRunner.MaxFailuresInARow).Sum(c => AttemptBound(c) * 2), limit.SpentUsd);
    }

    [Fact]
    public async Task A_judge_that_keeps_failing_stops_the_run()
    {
        var run = await Run(new StubProvider(), new StubJudge(fails: true), new SpendingLimit(100));

        Assert.Equal((StopReason.JudgeFailing, EvalRunner.MaxFailuresInARow), (run.Stopped, run.Results.Count));
    }

    [Fact]
    public async Task A_call_above_its_upper_bound_stops_the_run()
    {
        var run = await Run(new StubProvider(cost: 1m), new StubJudge(), new SpendingLimit(100));

        Assert.Equal((StopReason.PriceTooLow, 1), (run.Stopped, run.Results.Count));
    }

    [Theory]
    [InlineData(JudgeModel, "No price for vendor/model")]
    [InlineData(Model, "No price for vendor/judge")]
    public async Task A_model_or_judge_without_a_price_does_not_start(string priced, string message)
    {
        var provider = new StubProvider();

        var refused = await Assert.ThrowsAsync<PaidRunRefusedException>(() => Run(provider, new StubJudge(), new SpendingLimit(1), Prices(priced)));

        Assert.Contains(message, refused.Message);
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task A_paid_run_without_a_limit_does_not_start(int? limitUsd)
    {
        var provider = new StubProvider();

        await Assert.ThrowsAsync<PaidRunRefusedException>(() => Run(provider, new StubJudge(), new SpendingLimit(limitUsd)));

        Assert.Equal(0, provider.Calls);
    }

    private static Task<Comparison> Compare(decimal? limitUsd, CandidateSet? set = null, string provider = "fake")
    {
        var pricing = new PricingOptions();
        Candidates.AddPricesTo(pricing);
        return Comparison.RunAsync(set ?? Candidates, Full, provider, _ => new FakeExplanationProvider(), new FakeJudge(Candidates.Judge), pricing, new SpendingLimit(limitUsd), null, CancellationToken.None);
    }

    [Fact]
    public async Task One_unpriced_candidate_refuses_the_whole_comparison() =>
        await Assert.ThrowsAsync<PaidRunRefusedException>(() =>
            Compare(5, Candidates with { Candidates = [.. Candidates.Candidates, "vendor/unpriced"] }, "openrouter"));

    [Fact]
    public async Task The_limit_is_shared_by_all_candidates()
    {
        var comparison = await Compare(0.1m);
        var report = ComparisonWriter.Render(comparison);

        Assert.False(comparison.Complete);
        Assert.True(comparison.Limit.SpentUsd <= 0.1m);
        Assert.Contains("| Complete | **no**", report);
        Assert.Contains($"| {Candidates.Candidates[^1]} | not run |", report);
    }

    [Fact]
    public async Task The_comparison_report_follows_the_template()
    {
        var comparison = await Compare(null);
        var report = ComparisonWriter.Render(comparison);

        Assert.True(comparison.Complete);
        Assert.All(comparison.Runs, r => Assert.Equal(Full.Cases.Count, r.Results.Count));
        Assert.Equal(Candidates.Candidates.Select(c => $"## Explanation evaluation: {c}"), report.Split('\n').Where(l => l.StartsWith("## Explanation evaluation", StringComparison.Ordinal)));

        // Every line of the template occurs in the report, in the same order; {…} stands for any value.
        var lines = report.Split('\n');
        var at = 0;
        foreach (var expected in File.ReadLines(Path.Combine(Root, "evals/reports/TEMPLATE.md")).Where(l => l.Length > 0))
        {
            var pattern = "^" + string.Join(".+", Regex.Split(expected, @"\{[^}]*\}").Select(Regex.Escape)) + "$";
            at = Array.FindIndex(lines, at, l => Regex.IsMatch(l, pattern)) + 1;
            Assert.True(at > 0, $"Not in the report, or out of order: {expected}");
        }
    }

    [Fact]
    public void Every_candidate_and_the_judge_have_a_price_with_a_date_and_sources()
    {
        Assert.InRange(Candidates.Candidates.Count, 2, 3);
        Assert.True(Candidates.PricesCheckedOn > new DateOnly(2026, 12, 1));
        Assert.All([.. Candidates.Candidates, Candidates.Judge], model =>
        {
            var price = Candidates.Prices[model];
            Assert.True(price is { InputPerMillionTokens: > 0, OutputPerMillionTokens: > 0 });
            Assert.Contains(price.Sources, s => s.StartsWith($"https://openrouter.ai/{model}", StringComparison.Ordinal));
            Assert.Contains(price.Sources, s => !s.Contains("openrouter.ai", StringComparison.Ordinal));
        });
        Assert.DoesNotContain(Candidates.Judge, Candidates.Candidates);
    }

    [Fact]
    public void The_upper_bound_is_above_the_expected_cost_for_every_case()
    {
        var price = Prices(Model).Find(Model)!;

        Assert.All(Full.Cases, c => Assert.True(CostEstimate.ExplanationAttemptBound(price, c) > CostEstimate.ExpectedExplanations(price, [c])));
    }

    private sealed class BrokenChat : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new HttpRequestException("account 42 is out of credits");

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new UnreachableException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task A_failed_judge_call_is_recorded_without_the_providers_message()
    {
        var item = Full.Cases[0];

        var verdict = await new ChatJudge(new BrokenChat(), JudgeModel).GradeAsync(item, new ExplanationContent("x", null, null, "x", "x", null, null), CancellationToken.None);

        Assert.True(verdict.Failed);
        Assert.Null(verdict.Score);
        Assert.DoesNotContain("account 42", verdict.Reason);
    }
}
