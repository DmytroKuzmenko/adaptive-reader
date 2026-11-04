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
    public const string DocumentDuplicate = "document_duplicate";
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

    /// <summary>400 with <c>code = validation_failed</c> and an <c>errors</c> map of field name to messages.</summary>
    public static IResult Validation(string field, string message) =>
        Results.Problem(
            title: "One or more validation errors occurred.",
            detail: message,
            statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ErrorCodes.ValidationFailed,
                ["errors"] = new Dictionary<string, string[]> { [field] = [message] },
            });

    /// <summary>409 carrying the id of the document that already has the same language and text.</summary>
    public static IResult DocumentDuplicate(Guid existingDocumentId) =>
        Results.Problem(
            title: "A document with the same language and text already exists.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ErrorCodes.DocumentDuplicate,
                ["existingDocumentId"] = existingDocumentId,
            });

    private static IResult NotFound(string title, string code) =>
        Results.Problem(
            title: title,
            statusCode: StatusCodes.Status404NotFound,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
