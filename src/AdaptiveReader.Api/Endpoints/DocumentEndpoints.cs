using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Reading;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Api.Endpoints;

public sealed record ProgressSummaryResponse(int Percent, DateTimeOffset UpdatedAt);

public sealed record ProgressResponse(Guid SectionId, Guid SentenceId, int Percent, DateTimeOffset UpdatedAt);

public sealed record SaveProgressRequest(Guid SectionId, Guid SentenceId);

public sealed record DocumentSummaryResponse(
    Guid Id,
    string Title,
    string Language,
    int WordCount,
    int SectionCount,
    DateTimeOffset CreatedAt,
    ProgressSummaryResponse? Progress);

public sealed record CreateDocumentRequest(string? Language, string? Title, string? Text);

public sealed record UpdateDocumentRequest(string? Title);

/// <summary>Multipart form of <c>POST /api/documents/epub</c>; <c>language</c> and <c>title</c> are optional.</summary>
public sealed class ImportEpubForm
{
    public IFormFile? File { get; set; }

    public string? Language { get; set; }

    public string? Title { get; set; }
}

public static class EpubLimits
{
    /// <summary>MVP_SPEC S1a: larger files are rejected with 400 <c>file_too_large</c>.</summary>
    public const long MaxFileBytes = 20L * 1024 * 1024;

    /// <summary>Request bodies above this are cut off by the server with 413 before the endpoint runs.</summary>
    public const long MaxRequestBytes = 25L * 1024 * 1024;

    /// <summary>Required on the upload; the SPA sends it, a cross-origin HTML form cannot.</summary>
    public const string CsrfHeader = "X-Requested-With";
}

public sealed record CreatedDocumentResponse(Guid Id, string Title, string Language, int SectionCount, int WordCount);

public sealed record SectionSummaryResponse(Guid Id, int Order, string Title, int SentenceCount);

public sealed record DocumentResponse(
    Guid Id,
    string Title,
    string Language,
    int WordCount,
    DateTimeOffset CreatedAt,
    ProgressResponse? Progress,
    IReadOnlyList<SectionSummaryResponse> Sections);

public sealed record SentenceResponse(Guid Id, int Order, int ParagraphIndex, string Text);

/// <summary>A saved word or phrase in one sentence of the section; the reader marks the surface form (MVP_SPEC S11).</summary>
public sealed record EncounterMarkResponse(Guid SentenceId, string SurfaceForm, Guid VocabularyItemId);

public sealed record SectionResponse(
    Guid Id,
    Guid DocumentId,
    int Order,
    string Title,
    Guid? PreviousSectionId,
    Guid? NextSectionId,
    IReadOnlyList<SentenceResponse> Sentences,
    IReadOnlyList<EncounterMarkResponse> Encounters);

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

        group.MapPut("/{id:guid}/progress", SaveProgress)
            .WithName("SaveProgress")
            .Produces<ProgressResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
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

        group.MapPost("/epub", ImportEpub)
            .WithName("ImportEpub")
            .Accepts<ImportEpubForm>("multipart/form-data")
            .Produces<CreatedDocumentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            // Multipart forms can be posted cross-origin, unlike the JSON endpoints (ARCHITECTURE section 8). The
            // cookie is SameSite=Lax, and a custom header, which a cross-origin form cannot send, closes the rest.
            .AddEndpointFilter(RequireCsrfHeader)
            .WithMetadata(new RequestSizeLimitAttribute(EpubLimits.MaxRequestBytes));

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

        return await ImportAsync(user, db, language, request.Text, request.Title, ct);
    }

    private static async Task<IResult> ImportEpub(
        HttpRequest request,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        // The form is read here rather than bound, so that an oversized body becomes file_too_large, not a bare 400.
        if (!request.HasFormContentType)
        {
            return Problems.BadRequest("Send the book as multipart/form-data.", ErrorCodes.EpubInvalid);
        }

        IFormCollection fields;
        try
        {
            // The server's request size limit (Kestrel) and the multipart limit (any host) both stop oversized bodies.
            var limits = new FormOptions { MultipartBodyLengthLimit = EpubLimits.MaxRequestBytes };
            fields = await new FormFeature(request, limits).ReadFormAsync(ct);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Problems.FileTooLarge(EpubLimits.MaxFileBytes, StatusCodes.Status413PayloadTooLarge);
        }
        catch (InvalidDataException ex)
        {
            // The multipart reader reports both an exceeded length limit and malformed data this way.
            return ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase)
                ? Problems.FileTooLarge(EpubLimits.MaxFileBytes, StatusCodes.Status413PayloadTooLarge)
                : Problems.BadRequest("The upload is not valid multipart/form-data.", ErrorCodes.EpubInvalid);
        }

        var form = new ImportEpubForm { File = fields.Files["file"], Language = fields["language"], Title = fields["title"] };
        if (form.File is null || form.File.Length == 0)
        {
            return Problems.BadRequest("Choose an EPUB file.", ErrorCodes.EpubInvalid);
        }

        if (form.File.Length > EpubLimits.MaxFileBytes)
        {
            return Problems.FileTooLarge(EpubLimits.MaxFileBytes, StatusCodes.Status400BadRequest);
        }

        EpubBook book;
        try
        {
            // Copied into memory (at most 20 MB): the archive reader seeks, and the form's buffered stream is not
            // reliable for that on every host.
            using var buffer = new MemoryStream();
            await using (var upload = form.File.OpenReadStream())
            {
                await upload.CopyToAsync(buffer, ct);
            }

            buffer.Position = 0;
            book = EpubConverter.Convert(buffer);
        }
        catch (EpubFormatException ex)
        {
            return Problems.BadRequest($"This file cannot be read as an EPUB book: {ex.Message}", ErrorCodes.EpubInvalid);
        }

        // An explicit choice wins; otherwise the book's own dc:language decides (MVP_SPEC S1a).
        var code = string.IsNullOrWhiteSpace(form.Language) ? book.Language : form.Language;
        if (!DocumentLanguageExtensions.TryFromCode(code, out var language))
        {
            return Problems.BadRequest(
                string.IsNullOrWhiteSpace(form.Language)
                    ? "The book does not declare German or English; choose the language."
                    : "Language must be 'de' or 'en'.",
                ErrorCodes.InvalidLanguage);
        }

        var title = string.IsNullOrWhiteSpace(form.Title) ? book.Title : form.Title;
        return await ImportAsync(user, db, language, book.Text, title, ct);
    }

    /// <summary>The shared path of every import (pasted or converted): S1 rules, duplicate check, storage.</summary>
    private static async Task<IResult> ImportAsync(
        ICurrentUser user,
        AppDbContext db,
        DocumentLanguage language,
        string? text,
        string? title,
        CancellationToken ct)
    {
        Document document;
        try
        {
            document = DocumentImporter.Import(user.Id, language, text, title);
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
        var progress = await ReadingProgressQueries.LoadAsync(db, userId, [id], ct);
        return Results.Ok(new DocumentSummaryResponse(
            document.Id,
            document.Title,
            document.Language.ToCode(),
            document.WordCount,
            sectionCount,
            document.CreatedAt,
            progress.TryGetValue(id, out var p) ? new ProgressSummaryResponse(p.Percent, p.UpdatedAt) : null));
    }

    // Sections and sentences are removed by the database cascade.
    private static async Task<IResult> DeleteDocument(Guid id, ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var userId = user.Id;
        var deleted = await db.Documents.Where(d => d.Id == id && d.UserId == userId).ExecuteDeleteAsync(ct);
        return deleted == 0 ? Problems.DocumentNotFound() : Results.NoContent();
    }

    // Last activity = progress update time, or the creation time when the document was never read (MVP_SPEC S4).
    private static async Task<IResult> ListDocuments(ICurrentUser user, AppDbContext db, CancellationToken ct)
    {
        var userId = user.Id;
        var rows = await db.Documents
            .AsNoTracking()
            .Where(d => d.UserId == userId)
            .Select(d => new
            {
                d.Id,
                d.Title,
                d.Language,
                d.WordCount,
                SectionCount = d.Sections.Count(),
                d.CreatedAt,
                LastActivity = db.ReadingProgress
                    .Where(p => p.UserId == userId && p.DocumentId == d.Id)
                    .Select(p => (DateTimeOffset?)p.UpdatedAt)
                    .FirstOrDefault() ?? d.CreatedAt,
            })
            .OrderByDescending(d => d.LastActivity)
            .ThenByDescending(d => d.Id)
            .ToListAsync(ct);

        var progress = await ReadingProgressQueries.LoadAsync(db, userId, null, ct);

        IReadOnlyList<DocumentSummaryResponse> response = rows
            .Select(d => new DocumentSummaryResponse(
                d.Id,
                d.Title,
                d.Language.ToCode(),
                d.WordCount,
                d.SectionCount,
                d.CreatedAt,
                progress.TryGetValue(d.Id, out var p) ? new ProgressSummaryResponse(p.Percent, p.UpdatedAt) : null))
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

        var progress = await ReadingProgressQueries.LoadAsync(db, userId, [id], ct);

        return Results.Ok(new DocumentResponse(
            document.Id,
            document.Title,
            document.Language.ToCode(),
            document.WordCount,
            document.CreatedAt,
            progress.TryGetValue(id, out var p) ? new ProgressResponse(p.SectionId, p.SentenceId, p.Percent, p.UpdatedAt) : null,
            sections));
    }

    // Last write wins (MVP_SPEC S8). The only endpoint that changes progress; no GET does.
    private static async Task<IResult> SaveProgress(
        Guid id,
        SaveProgressRequest request,
        ICurrentUser user,
        AppDbContext db,
        CancellationToken ct)
    {
        var userId = user.Id;
        var documentExists = await db.Documents.AsNoTracking().AnyAsync(d => d.Id == id && d.UserId == userId, ct);
        if (!documentExists)
        {
            return Problems.DocumentNotFound();
        }

        var sentenceBelongs = await db.Sentences
            .AsNoTracking()
            .AnyAsync(s => s.Id == request.SentenceId
                && s.SectionId == request.SectionId
                && s.Section.DocumentId == id, ct);
        if (!sentenceBelongs)
        {
            return Problems.BadRequest(
                "The sentence does not belong to the section, or the section does not belong to the document.",
                ErrorCodes.InvalidPosition);
        }

        var now = DateTimeOffset.UtcNow;
        if (!await TryUpdateProgressAsync(db, userId, id, request, now, ct))
        {
            db.ReadingProgress.Add(new ReadingProgress
            {
                UserId = userId,
                DocumentId = id,
                SectionId = request.SectionId,
                SentenceId = request.SentenceId,
                UpdatedAt = now,
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // A concurrent request created the row first; this one then overwrites it.
                db.ChangeTracker.Clear();
                if (!await TryUpdateProgressAsync(db, userId, id, request, now, ct))
                {
                    throw;
                }
            }
        }

        var saved = (await ReadingProgressQueries.LoadAsync(db, userId, [id], ct))[id];
        return Results.Ok(new ProgressResponse(saved.SectionId, saved.SentenceId, saved.Percent, saved.UpdatedAt));
    }

    private static async Task<bool> TryUpdateProgressAsync(
        AppDbContext db,
        Guid userId,
        Guid documentId,
        SaveProgressRequest request,
        DateTimeOffset now,
        CancellationToken ct) =>
        await db.ReadingProgress
            .Where(p => p.UserId == userId && p.DocumentId == documentId)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.SectionId, request.SectionId)
                    .SetProperty(p => p.SentenceId, request.SentenceId)
                    .SetProperty(p => p.UpdatedAt, now),
                ct) > 0;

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

        var encounters = await db.WordEncounters
            .AsNoTracking()
            .Where(e => e.SectionId == sectionId && e.SentenceId != null)
            .Join(db.VocabularyItems.Where(i => i.UserId == userId), e => e.VocabularyItemId, i => i.Id, (e, i) => e)
            .OrderBy(e => e.CreatedAt)
            .Select(e => new EncounterMarkResponse(e.SentenceId!.Value, e.SurfaceForm, e.VocabularyItemId))
            .ToListAsync(ct);

        return Results.Ok(new SectionResponse(
            section.Id,
            section.DocumentId,
            section.Order,
            section.Title,
            previousSectionId,
            nextSectionId,
            sentences,
            encounters));
    }

    private static async ValueTask<object?> RequireCsrfHeader(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.Request.Headers.ContainsKey(EpubLimits.CsrfHeader)
            ? await next(context)
            : Problems.BadRequest($"The {EpubLimits.CsrfHeader} header is required.", ErrorCodes.CsrfHeaderMissing);
}
