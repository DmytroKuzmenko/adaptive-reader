using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Core.Vocabulary;

namespace AdaptiveReader.Api.Endpoints;

public sealed record SaveVocabularyRequest(string? Language, string? Headword, string? SurfaceForm, Guid SentenceId, string? Note);

public sealed record VocabularyItemSummaryResponse(Guid Id, string Headword, string Language, string Status, int EncounterCount);

public sealed record SaveVocabularyResponse(VocabularyItemSummaryResponse Item, Guid EncounterId, bool Created);

public sealed record VocabularyListItemResponse(
    Guid Id,
    string Headword,
    string Language,
    string Status,
    int EncounterCount,
    DateTimeOffset CreatedAt,
    string? LatestNote,
    string? LatestSentenceText);

public sealed record VocabularyPageResponse(IReadOnlyList<VocabularyListItemResponse> Items, int Page, int PageSize, int Total);

public sealed record EncounterResponse(
    Guid Id,
    string SurfaceForm,
    string SentenceText,
    string DocumentTitle,
    string? Note,
    Guid? SentenceId,
    Guid? DocumentId,
    Guid? SectionId,
    DateTimeOffset CreatedAt);

public sealed record VocabularyItemResponse(
    Guid Id,
    string Headword,
    string Language,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<EncounterResponse> Encounters);

public sealed record UpdateVocabularyItemRequest(string? Status, string? Headword);

public sealed record UpdateEncounterRequest(string? Note);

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

        group.MapGet("/", ListVocabulary)
            .WithName("ListVocabulary")
            .Produces<VocabularyPageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/{id:guid}", GetItem)
            .WithName("GetVocabularyItem")
            .Produces<VocabularyItemResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/{id:guid}", UpdateItem)
            .WithName("UpdateVocabularyItem")
            .Produces<VocabularyItemResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeleteItem)
            .WithName("DeleteVocabularyItem")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/{id:guid}/encounters/{encounterId:guid}", UpdateEncounter)
            .WithName("UpdateEncounter")
            .Produces<EncounterResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:guid}/encounters/{encounterId:guid}", DeleteEncounter)
            .WithName("DeleteEncounter")
            .Produces(StatusCodes.Status204NoContent)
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

    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    /// <summary>MVP_SPEC S11: newest first; search is a case-insensitive substring of the normalised headword.</summary>
    private static async Task<IResult> ListVocabulary(
        string? language,
        string? status,
        string? search,
        int? page,
        int? pageSize,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        var pageNumber = page ?? 1;
        var size = pageSize ?? DefaultPageSize;
        if (pageNumber < 1 || size is < 1 or > MaxPageSize)
        {
            return Problems.BadRequest($"Page must be at least 1 and page size between 1 and {MaxPageSize}.", ErrorCodes.InvalidPaging);
        }

        var userId = user.Id;
        var query = db.VocabularyItems.AsNoTracking().Where(i => i.UserId == userId);
        if (!string.IsNullOrEmpty(language))
        {
            if (!DocumentLanguageExtensions.TryFromCode(language, out var lang))
            {
                return Problems.BadRequest("Language must be 'de' or 'en'.", ErrorCodes.InvalidLanguage);
            }

            query = query.Where(i => i.Language == lang);
        }

        if (!string.IsNullOrEmpty(status))
        {
            if (!TryParseStatus(status, out var parsed))
            {
                return Problems.BadRequest("Status must be 'Learning' or 'Known'.", ErrorCodes.InvalidStatus);
            }

            query = query.Where(i => i.Status == parsed);
        }

        var term = HeadwordNormalizer.Normalize(search);
        if (term.Length > 0)
        {
            query = query.Where(i => i.NormalizedHeadword.Contains(term));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.Id)
            .Skip((pageNumber - 1) * size)
            .Take(size)
            .Select(i => new
            {
                i.Id,
                i.Headword,
                i.Language,
                i.Status,
                i.CreatedAt,
                Count = i.Encounters.Count,
                Latest = i.Encounters.OrderByDescending(e => e.CreatedAt).Select(e => new { e.Note, e.SentenceText }).FirstOrDefault(),
            })
            .ToListAsync(ct);

        return Results.Ok(new VocabularyPageResponse(
            items.Select(i => new VocabularyListItemResponse(
                i.Id, i.Headword, i.Language.ToCode(), i.Status.ToString(), i.Count, i.CreatedAt, i.Latest?.Note, i.Latest?.SentenceText)).ToList(),
            pageNumber,
            size,
            total));
    }

    private static async Task<IResult> GetItem(Guid id, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var item = await LoadAsync(db, user.Id, id, ct);
        return item is null ? Problems.VocabularyItemNotFound() : Results.Ok(ToResponse(item));
    }

    private static async Task<IResult> UpdateItem(
        Guid id,
        UpdateVocabularyItemRequest request,
        ICurrentUser user,
        VocabularyService vocabulary,
        AppDbContext db,
        CancellationToken ct)
    {
        VocabularyStatus? status = null;
        if (request.Status is not null)
        {
            if (!TryParseStatus(request.Status, out var parsed))
            {
                return Problems.BadRequest("Status must be 'Learning' or 'Known'.", ErrorCodes.InvalidStatus);
            }

            status = parsed;
        }

        try
        {
            await vocabulary.UpdateAsync(user.Id, id, status, request.Headword, ct);
        }
        catch (UpdateVocabularyException ex)
        {
            return ex.Error switch
            {
                UpdateVocabularyError.ItemNotFound => Problems.VocabularyItemNotFound(),
                UpdateVocabularyError.InvalidHeadword => Problems.BadRequest(ex.Message, ErrorCodes.InvalidHeadword),
                _ => Problems.HeadwordTaken(ex.Message, ex.ExistingItemId),
            };
        }

        return Results.Ok(ToResponse((await LoadAsync(db, user.Id, id, ct))!));
    }

    private static async Task<IResult> DeleteItem(Guid id, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var userId = user.Id;
        var deleted = await db.VocabularyItems.Where(i => i.Id == id && i.UserId == userId).ExecuteDeleteAsync(ct);
        return deleted == 0 ? Problems.VocabularyItemNotFound() : Results.NoContent();
    }

    private static async Task<IResult> UpdateEncounter(
        Guid id,
        Guid encounterId,
        UpdateEncounterRequest request,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > HeadwordNormalizer.MaxNoteLength })
        {
            return Problems.BadRequest($"The note can have at most {HeadwordNormalizer.MaxNoteLength} characters.", ErrorCodes.NoteTooLong);
        }

        var encounter = await FindEncounter(db, user.Id, id, encounterId).SingleOrDefaultAsync(ct);
        if (encounter is null)
        {
            return Problems.EncounterNotFound();
        }

        encounter.Note = note;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToResponse(encounter));
    }

    /// <summary>Deleting the last encounter keeps the item (MVP_SPEC S11).</summary>
    private static async Task<IResult> DeleteEncounter(Guid id, Guid encounterId, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var deleted = await FindEncounter(db, user.Id, id, encounterId).ExecuteDeleteAsync(ct);
        return deleted == 0 ? Problems.EncounterNotFound() : Results.NoContent();
    }

    private static IQueryable<WordEncounter> FindEncounter(AppDbContext db, Guid userId, Guid itemId, Guid encounterId) =>
        db.WordEncounters.Where(e =>
            e.Id == encounterId
            && e.VocabularyItemId == itemId
            && db.VocabularyItems.Any(i => i.Id == itemId && i.UserId == userId));

    private static Task<VocabularyItem?> LoadAsync(AppDbContext db, Guid userId, Guid id, CancellationToken ct) =>
        db.VocabularyItems
            .AsNoTracking()
            .Include(i => i.Encounters)
            .SingleOrDefaultAsync(i => i.Id == id && i.UserId == userId, ct);

    private static VocabularyItemResponse ToResponse(VocabularyItem item) => new(
        item.Id,
        item.Headword,
        item.Language.ToCode(),
        item.Status.ToString(),
        item.CreatedAt,
        item.UpdatedAt,
        item.Encounters.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).Select(ToResponse).ToList());

    private static EncounterResponse ToResponse(WordEncounter e) => new(
        e.Id, e.SurfaceForm, e.SentenceText, e.DocumentTitle, e.Note, e.SentenceId, e.DocumentId, e.SectionId, e.CreatedAt);

    /// <summary>Exactly <c>Learning</c> or <c>Known</c>, any casing; numbers are not statuses.</summary>
    private static bool TryParseStatus(string value, out VocabularyStatus status) =>
        Enum.TryParse(value, ignoreCase: true, out status) && Enum.IsDefined(status) && !int.TryParse(value, out _);
}