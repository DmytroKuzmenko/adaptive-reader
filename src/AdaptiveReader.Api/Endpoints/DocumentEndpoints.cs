using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AdaptiveReader.Api.Endpoints;

public sealed record DocumentSummaryResponse(
    Guid Id,
    string Title,
    string Language,
    int WordCount,
    int SectionCount,
    DateTimeOffset CreatedAt);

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

/// <summary>Body of <c>POST /api/documents</c>. Fields are nullable so that missing values yield a validation error.</summary>
public sealed record CreateDocumentRequest(string? Language, string? Title, string? Text);

public sealed record CreateDocumentResponse(Guid Id, string Title, string Language, int SectionCount, int WordCount);

/// <summary>Body of <c>PATCH /api/documents/{id}</c>.</summary>
public sealed record RenameDocumentRequest(string? Title);

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/documents").WithTags("Documents");

        group.MapGet("/", ListDocuments)
            .WithName("ListDocuments")
            .Produces<IReadOnlyList<DocumentSummaryResponse>>();

        group.MapPost("/", CreateDocument)
            .WithName("CreateDocument")
            .Produces<CreateDocumentResponse>(StatusCodes.Status201Created)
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

        group.MapGet("/{id:guid}", GetDocument)
            .WithName("GetDocument")
            .Produces<DocumentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/sections/{sectionId:guid}", GetSection)
            .WithName("GetSection")
            .Produces<SectionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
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

    private static async Task<IResult> CreateDocument(
        CreateDocumentRequest request,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        if (!DocumentLanguageExtensions.TryFromCode(request.Language, out var language))
        {
            return Problems.Validation("language", "Language must be 'de' or 'en'.");
        }

        var userId = user.Id;
        Document document;
        try
        {
            document = DocumentImporter.Import(userId, language, request.Text, request.Title);
        }
        catch (DocumentImportException exception)
        {
            var field = exception.Error == DocumentImportError.TitleTooLong ? "title" : "text";
            return Problems.Validation(field, exception.Message);
        }

        var existingId = await FindDocumentIdByHashAsync(db, userId, document.ContentHash, ct);
        if (existingId is not null)
        {
            return Problems.DocumentDuplicate(existingId.Value);
        }

        db.Documents.Add(document);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_documents_UserId_ContentHash",
        })
        {
            // A concurrent request imported the same text between the check above and the insert.
            db.ChangeTracker.Clear();
            var winnerId = await FindDocumentIdByHashAsync(db, userId, document.ContentHash, ct);
            if (winnerId is null)
            {
                throw;
            }

            return Problems.DocumentDuplicate(winnerId.Value);
        }

        return Results.Created(
            $"/api/documents/{document.Id}",
            new CreateDocumentResponse(
                document.Id,
                document.Title,
                document.Language.ToCode(),
                document.Sections.Count,
                document.WordCount));
    }

    private static async Task<IResult> RenameDocument(
        Guid id,
        RenameDocumentRequest request,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title))
        {
            return Problems.Validation("title", "Title is required.");
        }

        if (title.Length > DocumentLimits.MaxTitleLength)
        {
            return Problems.Validation("title", $"Title exceeds {DocumentLimits.MaxTitleLength} characters.");
        }

        var userId = user.Id;
        var updated = await db.Documents
            .Where(d => d.Id == id && d.UserId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(d => d.Title, title), ct);
        if (updated == 0)
        {
            return Problems.DocumentNotFound();
        }

        var row = await db.Documents
            .AsNoTracking()
            .Where(d => d.Id == id && d.UserId == userId)
            .Select(d => new
            {
                d.Id,
                d.Title,
                d.Language,
                d.WordCount,
                SectionCount = d.Sections.Count(),
                d.CreatedAt,
            })
            .FirstOrDefaultAsync(ct);

        // The document can only be missing here if it was deleted between the two statements.
        return row is null
            ? Problems.DocumentNotFound()
            : Results.Ok(new DocumentSummaryResponse(row.Id, row.Title, row.Language.ToCode(), row.WordCount, row.SectionCount, row.CreatedAt));
    }

    // Sections and sentences are removed by the database through the cascading foreign keys.
    private static async Task<IResult> DeleteDocument(Guid id, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var userId = user.Id;
        var deleted = await db.Documents
            .Where(d => d.Id == id && d.UserId == userId)
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Problems.DocumentNotFound() : Results.NoContent();
    }

    private static Task<Guid?> FindDocumentIdByHashAsync(AppDbContext db, Guid userId, string contentHash, CancellationToken ct) =>
        db.Documents
            .AsNoTracking()
            .Where(d => d.UserId == userId && d.ContentHash == contentHash)
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(ct);
}
