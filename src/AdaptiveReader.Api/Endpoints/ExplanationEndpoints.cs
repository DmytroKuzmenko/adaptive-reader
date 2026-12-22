using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Users;

namespace AdaptiveReader.Api.Endpoints;

public sealed record ExplainRequest(Guid SentenceId, string? SelectedText, string? Kind, bool Regenerate = false);

public sealed record ExplanationResponse(
    Guid Id,
    string Kind,
    string SelectedText,
    string? Headword,
    string? PartOfSpeech,
    string MeaningInContext,
    string Translation,
    string? TargetLanguageExplanation,
    string? GrammarNote,
    string Provider,
    string Model,
    string PromptVersion,
    bool Cached,
    DateTimeOffset CreatedAt);

/// <summary>Payload of the <c>field</c> stream event: one complete field of the explanation being written.</summary>
public sealed record ExplanationFieldEvent(string Name, string? Value);

/// <summary>Payload of the <c>error</c> stream event.</summary>
public sealed record ExplanationErrorEvent(string Code, string Message);

public static class ExplanationEndpoints
{
    public static IEndpointRouteBuilder MapExplanationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/explanations").WithTags("Explanations");

        group.MapPost("/", Explain)
            .WithName("Explain")
            .Produces<ExplanationResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // MVP_SPEC S12 streaming contract: `field`, `reset`, `done`, `error`. Validation errors come before the stream
        // as ordinary ProblemDetails.
        group.MapPost("/stream", ExplainStream)
            .WithName("ExplainStream")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<IResult> Explain(
        ExplainRequest request,
        ICurrentUser user,
        ExplanationService explanations,
        ExplanationAvailability availability,
        CancellationToken ct)
    {
        var (prepared, problem) = await PrepareAsync(request, user, explanations, availability, ct);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            var done = await explanations.ExplainAsync(prepared!, ct);
            return Results.Ok(ToResponse(done));
        }
        catch (ExplanationProviderException)
        {
            return Problems.ExplanationUnavailable();
        }
    }

    private static async Task<IResult> ExplainStream(
        ExplainRequest request,
        ICurrentUser user,
        ExplanationService explanations,
        ExplanationAvailability availability,
        HttpContext context,
        CancellationToken ct)
    {
        var (prepared, problem) = await PrepareAsync(request, user, explanations, availability, ct);
        if (problem is not null)
        {
            return problem;
        }

        // Proxies (Caddy, nginx) must not buffer the stream.
        context.Response.Headers["X-Accel-Buffering"] = "no";
        return TypedResults.ServerSentEvents(Events(explanations.StreamAsync(prepared!, ct), ct));
    }

    private static async IAsyncEnumerable<SseItem<object>> Events(
        IAsyncEnumerable<ExplanationEvent> events,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in events.WithCancellation(ct))
        {
            yield return item switch
            {
                ExplanationEvent.Field field => new SseItem<object>(new ExplanationFieldEvent(field.Name, field.Value), "field"),
                ExplanationEvent.Reset => new SseItem<object>(new { }, "reset"),
                ExplanationEvent.Done done => new SseItem<object>(ToResponse(done), "done"),
                ExplanationEvent.Failed failed => new SseItem<object>(
                    new ExplanationErrorEvent(ErrorCodes.ExplanationUnavailable, failed.Message),
                    "error"),
                _ => throw new InvalidOperationException($"Unknown explanation event {item.GetType().Name}."),
            };
        }
    }

    private static async Task<(PreparedExplanation? Prepared, IResult? Problem)> PrepareAsync(
        ExplainRequest request,
        ICurrentUser user,
        ExplanationService explanations,
        ExplanationAvailability availability,
        CancellationToken ct)
    {
        if (!availability.IsAvailable)
        {
            return (null, Problems.ExplanationUnavailable());
        }

        if (!Enum.TryParse<ExplanationKind>(request.Kind, ignoreCase: true, out var kind) || !Enum.IsDefined(kind) || int.TryParse(request.Kind, out _))
        {
            return (null, Problems.BadRequest("Kind must be 'word', 'phrase', or 'sentence'.", ErrorCodes.InvalidKind));
        }

        try
        {
            var prepared = await explanations.PrepareAsync(user.Id, request.SentenceId, request.SelectedText, kind, request.Regenerate, ct);
            return (prepared, null);
        }
        catch (ExplanationRequestException ex)
        {
            return (null, ex.Error switch
            {
                ExplanationRequestError.SentenceNotFound => Problems.SentenceNotFound(),
                ExplanationRequestError.SentenceTextMismatch => Problems.BadRequest(ex.Message, ErrorCodes.SentenceTextMismatch),
                ExplanationRequestError.SelectionLength => Problems.BadRequest(ex.Message, ErrorCodes.InvalidSelection),
                _ => Problems.BadRequest(ex.Message, ErrorCodes.SelectionNotInSentence),
            });
        }
    }

    private static ExplanationResponse ToResponse(ExplanationEvent.Done done)
    {
        var (row, content) = (done.Row, done.Content);
        return new ExplanationResponse(
            row.Id,
            row.Kind.ToString().ToLowerInvariant(),
            content.SelectedText,
            content.Headword,
            content.PartOfSpeech,
            content.MeaningInContext,
            content.Translation,
            content.TargetLanguageExplanation,
            content.GrammarNote,
            row.Provider,
            row.Model,
            row.PromptVersion,
            done.Cached,
            row.CreatedAt);
    }
}

/// <summary>
/// MVP_SPEC S15: explanations are available when a real provider is configured, or in Development and Testing with
/// the fake. A deployment without a provider hides the feature and answers 503.
/// </summary>
public sealed record ExplanationAvailability(bool IsAvailable);
