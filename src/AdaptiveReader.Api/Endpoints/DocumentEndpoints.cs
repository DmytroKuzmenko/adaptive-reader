using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Api.Endpoints;

public sealed record DocumentSummaryResponse(
    Guid Id,
    string Title,
    string Language,
    int WordCount,
    int SectionCount,
    DateTimeOffset CreatedAt);

public sealed record CreateDocumentRequest(string? Language, string? Title, string? Text);

public sealed record UpdateDocumentRequest(string? Title);

public sealed record CreatedDocumentResponse(Guid Id, string Title, string Language, int SectionCount, int WordCount);

public sealed record SectionSummaryResponse(Guid Id, int Order, string Title, int SentenceCount);

public sealed record DocumentResponse(
    Guid Id,
    string Title,
    string Language,
    int WordCount,
    DateTimeOffset CreatedAt,
    IReadOnlyList<SectionSummaryResponse> Sections);

public sealed record SentenceResponse(Guid Id, int Order, int ParagraphIndex, string Text);

public sealed record SectionResponse(
    Guid Id,
    Guid DocumentId,
    int Order,
    string Title,
    Guid? PreviousSectionId,
    Guid? NextSectionId,
    IReadOnlyList<SentenceResponse> Sentences);

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/documents").WithTags("Documents");

        group.MapGet("/", ListDocuments)
            .WithName("ListDocuments")
            .Produces<IReadOnlyList<DocumentSummaryResponse>>();

        group.MapGet("/{id:guid}", GetDocument)
            .WithName("GetDocument")
            .Produces<DocumentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/sections/{sectionId:guid}", GetSection)
            .WithName("GetSection")
            .Produces<SectionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", CreateDocument)
            .WithName("CreateDocument")
            .Produces<CreatedDocumentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPatch("/{id:guid}", RenameDocument)
            .WithName("RenameDocument")
            .Produces<DocumentSummaryResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:guid}", DeleteDocument)
            .WithName("DeleteDocument")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> CreateDocument(
        CreateDocumentRequest request,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        if (!DocumentLanguageExtensions.TryFromCode(request.Language, out var language))
        {
            return Problems.BadRequest("Language must be 'de' or 'en'.", ErrorCodes.InvalidLanguage);
        }

        Document document;
        try
        {
            document = DocumentImporter.Import(user.Id, language, request.Text, request.Title);
        }
        catch (DocumentImportException ex)
        {
            return ex.Error switch
            {
                DocumentImportError.EmptyText => Problems.BadRequest(ex.Message, ErrorCodes.EmptyText),
                DocumentImportError.TextTooLong => Problems.BadRequest(ex.Message, ErrorCodes.TextTooLong),
                DocumentImportError.TitleTooLong => Problems.BadRequest(ex.Message, ErrorCodes.TitleTooLong),
                _ => Problems.BadRequest(ex.Message, ErrorCodes.NoSentences),
            };
        }

        var userId = user.Id;
        var existingId = await FindByHashAsync(db, userId, document.ContentHash, ct);
        if (existingId is not null)
        {
            return Problems.Duplicate(existingId.Value);
        }

        db.Documents.Add(document);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent identical import won the unique index (UserId, ContentHash).
            db.ChangeTracker.Clear();
            var winner = await FindByHashAsync(db, userId, document.ContentHash, ct);
            if (winner is null)
            {
                throw;
            }

            return Problems.Duplicate(winner.Value);
        }

        return Results.Created(
            $"/api/documents/{document.Id}",
            new CreatedDocumentResponse(
                document.Id,
                document.Title,
                document.Language.ToCode(),
                document.Sections.Count,
                document.WordCount));
    }

    private static Task<Guid?> FindByHashAsync(AppDbContext db, Guid userId, string contentHash, CancellationToken ct) =>
        db.Documents
            .AsNoTracking()
            .Where(d => d.UserId == userId && d.ContentHash == contentHash)
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(ct);

    private static async Task<IResult> RenameDocument(
        Guid id,
        UpdateDocumentRequest request,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > DocumentLimits.MaxTitleLength)
        {
            return Problems.BadRequest(
                $"Title must be 1 to {DocumentLimits.MaxTitleLength} characters.",
                ErrorCodes.InvalidTitle);
        }

        var userId = user.Id;
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id && d.UserId == userId, ct);
        if (document is null)
        {
            return Problems.DocumentNotFound();
        }

        document.Title = title;
        await db.SaveChangesAsync(ct);

        var sectionCount = await db.Sections.CountAsync(s => s.DocumentId == id, ct);
        return Results.Ok(new DocumentSummaryResponse(
            document.Id,
            document.Title,
            document.Language.ToCode(),
            document.WordCount,
            sectionCount,
            document.CreatedAt));
    }

    // Sections and sentences are removed by the database cascade.
    private static async Task<IResult> DeleteDocument(Guid id, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var userId = user.Id;
        var deleted = await db.Documents.Where(d => d.Id == id && d.UserId == userId).ExecuteDeleteAsync(ct);
        return deleted == 0 ? Problems.DocumentNotFound() : Results.NoContent();
    }

    // Slice 1 has no reading progress, so last activity is the creation time (MVP_SPEC S4).
    private static async Task<IResult> ListDocuments(ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var userId = user.Id;
        var rows = await db.Documents
            .AsNoTracking()
            .Where(d => d.UserId == userId)
            .OrderByDescending(d => d.CreatedAt)
            .ThenByDescending(d => d.Id)
            .Select(d => new
            {
                d.Id,
                d.Title,
                d.Language,
                d.WordCount,
                SectionCount = d.Sections.Count(),
                d.CreatedAt,
            })
            .ToListAsync(ct);

        IReadOnlyList<DocumentSummaryResponse> response = rows
            .Select(d => new DocumentSummaryResponse(d.Id, d.Title, d.Language.ToCode(), d.WordCount, d.SectionCount, d.CreatedAt))
            .ToList();
        return Results.Ok(response);
    }

    private static async Task<IResult> GetDocument(Guid id, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var userId = user.Id;
        var document = await db.Documents
            .AsNoTracking()
            .Where(d => d.Id == id && d.UserId == userId)
            .Select(d => new { d.Id, d.Title, d.Language, d.WordCount, d.CreatedAt })
            .FirstOrDefaultAsync(ct);

        if (document is null)
        {
            return Problems.DocumentNotFound();
        }

        var sections = await db.Sections
            .AsNoTracking()
            .Where(s => s.DocumentId == id)
            .OrderBy(s => s.Order)
            .Select(s => new SectionSummaryResponse(s.Id, s.Order, s.Title, s.Sentences.Count()))
            .ToListAsync(ct);

        return Results.Ok(new DocumentResponse(
            document.Id,
            document.Title,
            document.Language.ToCode(),
            document.WordCount,
            document.CreatedAt,
            sections));
    }

    private static async Task<IResult> GetSection(
        Guid id,
        Guid sectionId,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        var userId = user.Id;
        var documentExists = await db.Documents
            .AsNoTracking()
            .AnyAsync(d => d.Id == id && d.UserId == userId, ct);
        if (!documentExists)
        {
            return Problems.DocumentNotFound();
        }

        var section = await db.Sections
            .AsNoTracking()
            .Where(s => s.Id == sectionId && s.DocumentId == id)
            .Select(s => new { s.Id, s.DocumentId, s.Order, s.Title })
            .FirstOrDefaultAsync(ct);
        if (section is null)
        {
            return Problems.SectionNotFound();
        }

        var previousSectionId = await db.Sections
            .AsNoTracking()
            .Where(s => s.DocumentId == id && s.Order < section.Order)
            .OrderByDescending(s => s.Order)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);

        var nextSectionId = await db.Sections
            .AsNoTracking()
            .Where(s => s.DocumentId == id && s.Order > section.Order)
            .OrderBy(s => s.Order)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);

        var sentences = await db.Sentences
            .AsNoTracking()
            .Where(s => s.SectionId == sectionId)
            .OrderBy(s => s.Order)
            .Select(s => new SentenceResponse(s.Id, s.Order, s.ParagraphIndex, s.Text))
            .ToListAsync(ct);

        return Results.Ok(new SectionResponse(
            section.Id,
            section.DocumentId,
            section.Order,
            section.Title,
            previousSectionId,
            nextSectionId,
            sentences));
    }
}
