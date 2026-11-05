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
    public const string InvalidExplanationLanguage = "invalid_explanation_language";
    public const string Unauthorized = "unauthorized";
    public const string InvalidCredentials = "invalid_credentials";
    public const string TooManyRequests = "too_many_requests";
    public const string Forbidden = "forbidden";
    public const string CrossSiteRequest = "cross_site_request";
    public const string NotInitialized = "not_initialized";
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
            401 => Unauthorized,
            403 => Forbidden,
            404 => NotFound,
            429 => TooManyRequests,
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

    public static IResult Unauthorized(string title, string code) =>
        Results.Problem(
            title: title,
            statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult Forbidden(string title, string code) =>
        Results.Problem(
            title: title,
            statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>The database exists but the single user row is missing: <c>--migrate</c> has not been run.</summary>
    public static IResult NotInitialized() =>
        Results.Problem(
            title: "The database has not been initialised. Run the --migrate step (see docs/DEPLOYMENT.md).",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.NotInitialized });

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
