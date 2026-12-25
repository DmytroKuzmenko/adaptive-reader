using System.Text;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Evals;

/// <summary>A paid run was asked for without a limit, or with a model that has no price. Nothing was sent.</summary>
public sealed class PaidRunRefusedException(string message) : Exception(message);

/// <summary>
/// The spending limit of one launch, shared by every model and the judge. A call is made only when its upper bound
/// still fits, so the limit is not something the run notices after crossing it.
/// </summary>
/// <param name="limitUsd">Null only for the fake provider, which costs nothing.</param>
public sealed class SpendingLimit(decimal? limitUsd)
{
    public decimal? LimitUsd => limitUsd;

    /// <summary>Reported or estimated cost; the upper bound for calls whose cost is unknown (failures, retries).</summary>
    public decimal SpentUsd { get; private set; }

    public bool Allows(decimal upperBoundUsd) => limitUsd is null || SpentUsd + upperBoundUsd <= limitUsd;

    public void Add(decimal costUsd) => SpentUsd += costUsd;
}

/// <summary>What calls can cost at most, and what a run will probably cost.</summary>
public static class CostEstimate
{
    /// <summary>Added to every prompt for message framing and the instructions a provider adds for a JSON schema.</summary>
    private const int OverheadTokens = 500;

    // Assumptions of the expected cost only; the limit never uses them.
    private const int CharactersPerToken = 3;
    private const int ExpectedExplanationTokens = 250;
    private const int ExpectedJudgeTokens = 60;

    /// <summary>One attempt: a token is at least one UTF-8 byte, and the output is capped by the request.</summary>
    public static decimal ExplanationAttemptBound(ModelPrice price, EvalCase item) =>
        Usd(price, Encoding.UTF8.GetByteCount(ExplanationPrompt(item)) + OverheadTokens, ExplanationPrompts.MaxOutputTokens);

    public static decimal JudgeBound(ModelPrice price, EvalCase item, ExplanationContent content) =>
        Usd(price, Encoding.UTF8.GetByteCount(ChatJudge.SystemPrompt + ChatJudge.UserPrompt(item, content)) + OverheadTokens, ChatJudge.MaxOutputTokens);

    /// <summary>The probable cost of explaining every case once, without retries.</summary>
    public static decimal ExpectedExplanations(ModelPrice price, IReadOnlyList<EvalCase> cases) =>
        cases.Sum(c => Usd(price, ExplanationPrompt(c).Length / CharactersPerToken, ExpectedExplanationTokens));

    /// <summary>The probable cost of grading every case once.</summary>
    public static decimal ExpectedJudge(ModelPrice price, IReadOnlyList<EvalCase> cases) =>
        cases.Sum(c => Usd(price, ((ChatJudge.SystemPrompt + ChatJudge.UserPrompt(c, NoContent)).Length / CharactersPerToken) + ExpectedExplanationTokens, ExpectedJudgeTokens));

    private static readonly ExplanationContent NoContent = new(string.Empty, null, null, string.Empty, string.Empty, null, null);

    private static string ExplanationPrompt(EvalCase item)
    {
        var request = item.ToRequest();
        return ExplanationPrompts.System(request) + ExplanationPrompts.User(request) + ExplanationPrompts.JsonSchema;
    }

    private static decimal Usd(ModelPrice price, int inputTokens, int outputTokens) =>
        ((inputTokens * price.InputPerMillionTokens) + (outputTokens * price.OutputPerMillionTokens)) / 1_000_000m;
}
