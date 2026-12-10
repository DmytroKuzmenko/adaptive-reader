using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Core.Vocabulary;

namespace AdaptiveReader.Api.Endpoints;

public sealed record SaveVocabularyRequest(string? Language, string? Headword, string? SurfaceForm, Guid SentenceId, string? Note);

public sealed record VocabularyItemSummaryResponse(Guid Id, string Headword, string Language, string Status, int EncounterCount);

public sealed record SaveVocabularyResponse(VocabularyItemSummaryResponse Item, Guid EncounterId, bool Created);

public static class VocabularyEndpoints
{
    public static IEndpointRouteBuilder MapVocabularyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/vocabulary").WithTags("Vocabulary");

        group.MapPost("/", SaveVocabulary)
            .WithName("SaveVocabulary")
            .Produces<SaveVocabularyResponse>(StatusCodes.Status201Created)
            .Produces<SaveVocabularyResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    /// <summary>MVP_SPEC S10: 201 when the item is new, 200 when an existing item gained or updated an encounter.</summary>
    private static async Task<IResult> SaveVocabulary(
        SaveVocabularyRequest request,
        ICurrentUser user,
        VocabularyService vocabulary,
        CancellationToken ct)
    {
        if (!DocumentLanguageExtensions.TryFromCode(request.Language, out var language))
        {
            return Problems.BadRequest("Language must be 'de' or 'en'.", ErrorCodes.InvalidLanguage);
        }

        SaveVocabularyResult result;
        try
        {
            result = await vocabulary.SaveAsync(
                new SaveVocabularyCommand(user.Id, language, request.Headword, request.SurfaceForm, request.SentenceId, request.Note),
                ct);
        }
        catch (SaveVocabularyException ex)
        {
            return ex.Error switch
            {
                SaveVocabularyError.SentenceNotFound => Problems.SentenceNotFound(),
                SaveVocabularyError.InvalidHeadword => Problems.BadRequest(ex.Message, ErrorCodes.InvalidHeadword),
                SaveVocabularyError.InvalidSurfaceForm => Problems.BadRequest(ex.Message, ErrorCodes.InvalidSurfaceForm),
                SaveVocabularyError.NoteTooLong => Problems.BadRequest(ex.Message, ErrorCodes.NoteTooLong),
                SaveVocabularyError.SurfaceFormNotInSentence => Problems.BadRequest(ex.Message, ErrorCodes.SurfaceFormNotInSentence),
                _ => Problems.BadRequest(ex.Message, ErrorCodes.LanguageMismatch),
            };
        }

        var item = result.Item;
        var body = new SaveVocabularyResponse(
            new VocabularyItemSummaryResponse(item.Id, item.Headword, item.Language.ToCode(), item.Status.ToString(), result.EncounterCount),
            result.Encounter.Id,
            result.ItemCreated);
        return result.ItemCreated
            ? Results.Created($"/api/vocabulary/{item.Id}", body)
            : Results.Ok(body);
    }
}
