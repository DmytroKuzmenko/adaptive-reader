using System.ClientModel;
using System.Text.Json;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Providers.Explanations;
using Microsoft.Extensions.AI;

namespace AdaptiveReader.Evals;

public sealed record JudgeVerdict(int? Score, string Reason, int? InputTokens = null, int? OutputTokens = null, string? Model = null, decimal? CostUsd = null, bool Failed = false);

public interface IJudge
{
    string Name { get; }

    Task<JudgeVerdict> GradeAsync(EvalCase item, ExplanationContent content, CancellationToken ct);
}

/// <summary>
/// Model-graded check (DECISIONS D17): does the explanation convey the reference meaning? A 1–5 rubric with a
/// one-line reason. Versioned like the explanation prompt; an aid next to the deterministic checks, not ground truth.
/// </summary>
public sealed class ChatJudge(IChatClient chat, string model) : IJudge
{
    public const string PromptVersion = "judge-v1";

    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {
          "type": "object",
          "properties": { "score": { "type": "integer" }, "reason": { "type": "string" } },
          "required": ["score", "reason"],
          "additionalProperties": false
        }
        """).RootElement.Clone();

    public const int MaxOutputTokens = 120;

    public const string SystemPrompt = """
        You grade an explanation written for a language learner. Compare it with the reference meaning.
        Score 1–5:
        5 = the meaning in context and the translation are correct and match the reference;
        4 = correct with a minor imprecision;
        3 = partly correct, or correct but explains the wrong scope (for example the whole sentence instead of the selection);
        2 = mostly wrong or misleading;
        1 = wrong, or about something else.
        Judge meaning only, not style. The explanation may be written in another language than the reference.
        Answer with JSON: {"score": <1-5>, "reason": "<one short sentence in English>"}.
        """;

    public string Name => model;

    public static string UserPrompt(EvalCase item, ExplanationContent content) => $"""
        Text language: {item.Language}
        Sentence: {item.Sentence}
        Selection ({item.Kind}): {item.SelectedText}
        Reference meaning: {item.Expected.Meaning}

        Explanation to grade:
        meaningInContext: {content.MeaningInContext}
        translation: {content.Translation}
        grammarNote: {content.GrammarNote ?? "(none)"}
        """;

    public async Task<JudgeVerdict> GradeAsync(EvalCase item, ExplanationContent content, CancellationToken ct)
    {
        ChatResponse response;
        try
        {
            response = await chat.GetResponseAsync(
                [new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, UserPrompt(item, content))],
                new ChatOptions
                {
                    ModelId = model,
                    Temperature = 0f,
                    MaxOutputTokens = MaxOutputTokens,
                    ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema, "grade"),
                },
                ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // One failed grade must not lose the answers already paid for. The runner counts its upper bound as spent.
            return new JudgeVerdict(null, $"judge call failed ({ProviderFailure.Describe(ex)})", Failed: true);
        }

        var input = (int?)response.Usage?.InputTokenCount;
        var output = (int?)response.Usage?.OutputTokenCount;
        var cost = OpenRouter.ReportedCost(response.RawRepresentation);
        try
        {
            using var json = JsonDocument.Parse(response.Text);
            var score = json.RootElement.GetProperty("score").GetInt32();
            return new JudgeVerdict(score is >= 1 and <= 5 ? score : null, json.RootElement.GetProperty("reason").GetString() ?? string.Empty, input, output, response.ModelId ?? model, cost);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new JudgeVerdict(null, "judge output unreadable", input, output, response.ModelId ?? model, cost);
        }
    }
}

/// <summary>Used with the fake provider (CI): proves the pipeline without a model.</summary>
/// <param name="model">The judge it stands in for; it then reports tokens, so that cost and limit are exercised.</param>
public sealed class FakeJudge(string? model = null) : IJudge
{
    public string Name => model ?? "fake-judge";

    public Task<JudgeVerdict> GradeAsync(EvalCase item, ExplanationContent content, CancellationToken ct) =>
        Task.FromResult(model is null
            ? new JudgeVerdict(3, "fake judge: no grading")
            : new JudgeVerdict(3, "fake judge: no grading", InputTokens: 300, OutputTokens: 30, Model: model));
}

/// <summary>A failure as it may appear in a published report: the status, never the provider's message (it can name the account).</summary>
internal static class ProviderFailure
{
    public static string Describe(Exception exception)
    {
        for (var ex = exception; ex is not null; ex = ex.InnerException)
        {
            if (ex is ClientResultException { Status: > 0 } client)
            {
                return $"HTTP {client.Status}";
            }
        }

        return (exception.InnerException ?? exception).GetType().Name;
    }
}
