using Microsoft.AspNetCore.Mvc;

namespace AdaptiveReader.Api.Endpoints;

/// <summary>
/// The single list of stable error codes returned in the <c>code</c> extension of every ProblemDetails.
/// Add a code here before using it anywhere.
/// </summary>
public static class ErrorCodes
{
    public const string DocumentNotFound = "document_not_found";
    public const string SectionNotFound = "section_not_found";
    public const string InvalidLanguage = "invalid_language";
    public const string EmptyText = "empty_text";
    public const string TextTooLong = "text_too_long";
    public const string TitleTooLong = "title_too_long";
    public const string InvalidTitle = "invalid_title";
    public const string NoSentences = "no_sentences";
    public const string DuplicateDocument = "duplicate_document";
    public const string InvalidPosition = "invalid_position";
    public const string NotFound = "not_found";
    public const string ValidationFailed = "validation_failed";
    public const string DatabaseUnavailable = "database_unavailable";
    public const string InternalError = "internal_error";
    public const string RequestFailed = "request_failed";

    /// <summary>Gives ProblemDetails produced by the framework (unknown route, unhandled exception) a code too.</summary>
    internal static void EnsureCode(ProblemDetails problem)
    {
        if (problem.Extensions.ContainsKey("code"))
        {
            return;
        }

        problem.Extensions["code"] = problem.Status switch
        {
            400 => ValidationFailed,
            404 => NotFound,
            >= 500 => InternalError,
            _ => RequestFailed,
        };
    }
}

internal static class Problems
{
    public static IResult DocumentNotFound() =>
        NotFound("Document not found.", ErrorCodes.DocumentNotFound);

    public static IResult SectionNotFound() =>
        NotFound("Section not found.", ErrorCodes.SectionNotFound);

    public static IResult DatabaseUnavailable() =>
        Results.Problem(
            title: "Database unavailable.",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.DatabaseUnavailable });

    public static IResult BadRequest(string title, string code) =>
        Results.Problem(
            title: title,
            statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>409 carrying the id of the document that already has this content (MVP_SPEC S1).</summary>
    public static IResult Duplicate(Guid existingDocumentId) =>
        Results.Problem(
            title: "A document with the same language and text already exists.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ErrorCodes.DuplicateDocument,
                ["documentId"] = existingDocumentId,
            });

    private static IResult NotFound(string title, string code) =>
        Results.Problem(
            title: title,
            statusCode: StatusCodes.Status404NotFound,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
