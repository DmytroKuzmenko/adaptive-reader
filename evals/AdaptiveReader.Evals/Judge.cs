using System.Text.Json;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Providers.Explanations;
using Microsoft.Extensions.AI;

namespace AdaptiveReader.Evals;

public sealed record JudgeVerdict(int? Score, string Reason, int? InputTokens = null, int? OutputTokens = null, string? Model = null, decimal? CostUsd = null);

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

    public string Name => model;

    public async Task<JudgeVerdict> GradeAsync(EvalCase item, ExplanationContent content, CancellationToken ct)
    {
        var system = """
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
        var user = $"""
            Text language: {item.Language}
            Sentence: {item.Sentence}
            Selection ({item.Kind}): {item.SelectedText}
            Reference meaning: {item.Expected.Meaning}

            Explanation to grade:
            meaningInContext: {content.MeaningInContext}
            translation: {content.Translation}
            grammarNote: {content.GrammarNote ?? "(none)"}
            """;
        var response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.System, system), new ChatMessage(ChatRole.User, user)],
            new ChatOptions
            {
                ModelId = model,
                Temperature = 0f,
                MaxOutputTokens = 120,
                ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema, "grade"),
            },
            ct);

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
public sealed class FakeJudge : IJudge
{
    public string Name => "fake-judge";

    public Task<JudgeVerdict> GradeAsync(EvalCase item, ExplanationContent content, CancellationToken ct) =>
        Task.FromResult(new JudgeVerdict(3, "fake judge: no grading"));
}
