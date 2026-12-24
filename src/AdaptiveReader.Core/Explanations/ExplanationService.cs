using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Usage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AdaptiveReader.Core.Explanations;

public enum ExplanationRequestError
{
    SentenceNotFound,
    SelectionNotInSentence,
    SelectionLength,
    SentenceTextMismatch,
}

public sealed class ExplanationRequestException(ExplanationRequestError error, string message) : Exception(message)
{
    public ExplanationRequestError Error { get; } = error;
}

/// <summary>A validated request: either already answered from storage or ready to send to the provider.</summary>
public sealed record PreparedExplanation(
    Guid UserId,
    Guid SentenceId,
    string CacheKey,
    ExplanationRequest Request,
    GeneratedExplanation? Stored);

/// <summary>What the explanation endpoints send: complete fields as they arrive, a restart marker, the result, or a failure.</summary>
public abstract record ExplanationEvent
{
    private ExplanationEvent()
    {
    }

    public sealed record Field(string Name, string? Value) : ExplanationEvent;

    public sealed record Reset : ExplanationEvent;

    public sealed record Done(GeneratedExplanation Row, ExplanationContent Content, bool Cached) : ExplanationEvent;

    public sealed record Failed(string Message) : ExplanationEvent;
}

/// <summary>
/// Contextual explanations (MVP_SPEC S12): validation, context, storage lookup, one provider call on a miss, storage
/// of the validated result. It never retries; that is the provider adapter's job.
/// </summary>
public sealed class ExplanationService(
    AppDbContext db,
    IExplanationProvider provider,
    PricingOptions pricing,
    CacheHitRecording cacheHits,
    ILogger<ExplanationService> logger)
{
    public const int MaxSelectionLength = 100;

    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    /// <exception cref="ExplanationRequestException">The request violates a rule from S12.</exception>
    public async Task<PreparedExplanation> PrepareAsync(
        Guid userId,
        Guid sentenceId,
        string? selectedText,
        ExplanationKind kind,
        bool regenerate,
        CancellationToken ct)
    {
        var sentence = await db.Sentences
            .Where(s => s.Id == sentenceId)
            .Join(db.Sections, s => s.SectionId, section => section.Id, (s, section) => new { s.Id, s.Text, s.Order, s.SectionId, section.DocumentId })
            .Join(db.Documents, x => x.DocumentId, d => d.Id, (x, d) => new { x.Id, x.Text, x.Order, x.SectionId, d.Language, d.UserId })
            .Where(x => x.UserId == userId)
            .SingleOrDefaultAsync(ct)
            ?? throw new ExplanationRequestException(ExplanationRequestError.SentenceNotFound, "Sentence not found.");

        var selection = selectedText ?? string.Empty;
        if (kind == ExplanationKind.Sentence)
        {
            if (!string.Equals(selection.Trim(), sentence.Text, StringComparison.Ordinal))
            {
                throw new ExplanationRequestException(
                    ExplanationRequestError.SentenceTextMismatch,
                    "For a sentence explanation the selected text must be the whole sentence.");
            }

            selection = sentence.Text;
        }
        else
        {
            selection = selection.Trim();
            if (selection.Length is < 1 or > MaxSelectionLength)
            {
                throw new ExplanationRequestException(
                    ExplanationRequestError.SelectionLength,
                    $"The selection must have 1–{MaxSelectionLength} characters.");
            }

            if (!sentence.Text.Contains(selection, StringComparison.Ordinal))
            {
                throw new ExplanationRequestException(
                    ExplanationRequestError.SelectionNotInSentence,
                    "The selected text does not occur in the sentence.");
            }
        }

        var neighbours = await db.Sentences
            .Where(s => s.SectionId == sentence.SectionId && (s.Order == sentence.Order - 1 || s.Order == sentence.Order + 1))
            .Select(s => new { s.Order, s.Text })
            .ToListAsync(ct);
        var context = ExplanationContext.Build(
            neighbours.SingleOrDefault(n => n.Order == sentence.Order - 1)?.Text,
            sentence.Text,
            neighbours.SingleOrDefault(n => n.Order == sentence.Order + 1)?.Text,
            selection);

        var language = await db.Users.Where(u => u.Id == userId).Select(u => u.ExplanationLanguage).SingleAsync(ct);
        var key = ExplanationCacheKey.Compute(sentence.Id, kind, language, ExplanationPrompts.Version, selection);
        var stored = regenerate
            ? null
            : await db.GeneratedExplanations
                .AsNoTracking()
                .Where(e => e.UserId == userId && e.CacheKey == key)
                .OrderByDescending(e => e.CreatedAt)
                .FirstOrDefaultAsync(ct);

        var request = new ExplanationRequest(sentence.Language, language, kind, selection, context, ExplanationPrompts.Version);
        return new PreparedExplanation(userId, sentence.Id, key, request, stored);
    }

    /// <summary>
    /// The explanation as events. A stored result is a single <see cref="ExplanationEvent.Done"/>; otherwise fields
    /// are reported as soon as they are complete, and the validated result is stored before <c>Done</c> is sent.
    /// A cancelled stream stores nothing.
    /// </summary>
    public async IAsyncEnumerable<ExplanationEvent> StreamAsync(PreparedExplanation prepared, [EnumeratorCancellation] CancellationToken ct)
    {
        using var activity = AiTelemetry.Source.StartActivity("explanation");
        activity?.SetTag("adaptive_reader.explanation.kind", prepared.Request.Kind.ToString().ToLowerInvariant());
        activity?.SetTag("adaptive_reader.explanation.prompt_version", prepared.Request.PromptVersion);
        activity?.SetTag("adaptive_reader.explanation.language", prepared.Request.ExplanationLanguage);

        if (prepared.Stored is { } stored)
        {
            activity?.SetTag("adaptive_reader.cache_hit", true);
            AiTelemetry.ExplanationRequests.Add(1, new KeyValuePair<string, object?>("outcome", "cached"));
            if (cacheHits.Enabled)
            {
                db.AiCacheHits.Add(new AiCacheHit
                {
                    Id = Guid.CreateVersion7(),
                    UserId = prepared.UserId,
                    Feature = "explanations",
                    Model = stored.Model,
                    OccurredAt = DateTimeOffset.UtcNow,
                });
                await db.SaveChangesAsync(ct);
            }

            logger.LogInformation(
                "Explanation served from storage ({Provider}, {Model}, prompt {PromptVersion})",
                stored.Provider,
                stored.Model,
                stored.PromptVersion);
            yield return new ExplanationEvent.Done(stored, Deserialize(stored.Result), Cached: true);
            yield break;
        }

        var watch = Stopwatch.StartNew();
        var output = new StringBuilder();
        var emitted = 0;
        ExplanationResult? result = null;
        Exception? failure = null;

        await using (var items = provider.StreamAsync(prepared.Request, ct).GetAsyncEnumerator(ct))
        {
            while (true)
            {
                ExplanationStreamItem item;
                try
                {
                    if (!await items.MoveNextAsync())
                    {
                        break;
                    }

                    item = items.Current;
                }
                catch (ExplanationProviderException ex)
                {
                    failure = ex;
                    break;
                }

                switch (item)
                {
                    case ExplanationStreamItem.Chunk chunk:
                        output.Append(chunk.Text);
                        var fields = ExplanationContentParser.CompleteFields(output.ToString());
                        for (; emitted < fields.Count; emitted++)
                        {
                            var (name, value) = fields[emitted];
                            if (IsShown(name, prepared.Request.Kind))
                            {
                                yield return new ExplanationEvent.Field(name, value);
                            }
                        }

                        break;
                    case ExplanationStreamItem.Reset:
                        output.Clear();
                        emitted = 0;
                        yield return new ExplanationEvent.Reset();
                        break;
                    case ExplanationStreamItem.Completed completed:
                        result = completed.Result;
                        break;
                }
            }
        }

        activity?.SetTag("adaptive_reader.cache_hit", false);
        if (result is null)
        {
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, failure?.Message ?? "no result");
            AiTelemetry.ExplanationRequests.Add(1, new KeyValuePair<string, object?>("outcome", "failed"));
            logger.LogWarning(failure, "Explanation failed after {LatencyMs} ms", watch.ElapsedMilliseconds);
            yield return new ExplanationEvent.Failed("The explanation service is unavailable. Try again.");
            yield break;
        }

        var row = new GeneratedExplanation
        {
            Id = Guid.CreateVersion7(),
            UserId = prepared.UserId,
            CacheKey = prepared.CacheKey,
            SentenceId = prepared.SentenceId,
            Kind = prepared.Request.Kind,
            TargetLanguage = prepared.Request.TargetLanguage,
            ExplanationLanguage = prepared.Request.ExplanationLanguage,
            SelectedText = prepared.Request.SelectedText,
            ContextText = prepared.Request.Context.Text,
            Result = JsonSerializer.Serialize(result.Content, Json),
            Provider = result.Provider,
            Model = result.Model,
            PromptVersion = prepared.Request.PromptVersion,
            InputTokens = result.InputTokens,
            OutputTokens = result.OutputTokens,
            LatencyMs = (int)watch.ElapsedMilliseconds,
            // The provider's own figure when it reports one; otherwise an estimate from the price table (D16, D19).
            EstimatedCostUsd = result.CostUsd ?? pricing.Estimate(result.Model, result.InputTokens, result.OutputTokens),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.GeneratedExplanations.Add(row);
        await db.SaveChangesAsync(ct);

        var model = new KeyValuePair<string, object?>("gen_ai.request.model", row.Model);
        AiTelemetry.ExplanationRequests.Add(1, new KeyValuePair<string, object?>("outcome", "generated"), model);
        AiTelemetry.ProviderLatency.Record(row.LatencyMs, model);
        AiTelemetry.Tokens.Add(row.InputTokens ?? 0, model, new KeyValuePair<string, object?>("gen_ai.token.type", "input"));
        AiTelemetry.Tokens.Add(row.OutputTokens ?? 0, model, new KeyValuePair<string, object?>("gen_ai.token.type", "output"));
        if (row.EstimatedCostUsd is { } cost)
        {
            AiTelemetry.EstimatedCost.Add((double)cost, model);
        }

        activity?.SetTag("gen_ai.request.model", row.Model);
        activity?.SetTag("gen_ai.usage.input_tokens", row.InputTokens);
        activity?.SetTag("gen_ai.usage.output_tokens", row.OutputTokens);
        activity?.SetTag("adaptive_reader.estimated_cost_usd", (double?)row.EstimatedCostUsd);

        logger.LogInformation(
            "Explanation generated by {Provider} {Model} in {LatencyMs} ms ({InputTokens} in, {OutputTokens} out tokens, {EstimatedCostUsd} USD)",
            row.Provider,
            row.Model,
            row.LatencyMs,
            row.InputTokens,
            row.OutputTokens,
            row.EstimatedCostUsd);
        yield return new ExplanationEvent.Done(row, result.Content, Cached: false);
    }

    /// <summary>The complete result without intermediate events (the non-streaming endpoint).</summary>
    /// <exception cref="ExplanationProviderException">The provider failed.</exception>
    public async Task<ExplanationEvent.Done> ExplainAsync(PreparedExplanation prepared, CancellationToken ct)
    {
        await foreach (var item in StreamAsync(prepared, ct))
        {
            switch (item)
            {
                case ExplanationEvent.Done done:
                    return done;
                case ExplanationEvent.Failed failed:
                    throw new ExplanationProviderException(failed.Message);
            }
        }

        throw new ExplanationProviderException("The explanation stream ended without a result.");
    }

    public static ExplanationContent Deserialize(string json) =>
        JsonSerializer.Deserialize<ExplanationContent>(json, Json)
        ?? throw new InvalidOperationException("Stored explanation is empty.");

    private static bool IsShown(string field, ExplanationKind kind) =>
        ExplanationContentParser.FieldNames.Contains(field)
        && !(kind == ExplanationKind.Sentence && field is "headword" or "partOfSpeech");
}
