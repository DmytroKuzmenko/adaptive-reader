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
    public const string InvalidCredentials = "invalid_credentials";
    public const string Unauthenticated = "unauthenticated";
    public const string RateLimited = "rate_limited";
    public const string InvalidExplanationLanguage = "invalid_explanation_language";
    public const string UserNotFound = "user_not_found";
    public const string EpubInvalid = "epub_invalid";
    public const string FileTooLarge = "file_too_large";
    public const string CsrfHeaderMissing = "csrf_header_missing";
    public const string SentenceNotFound = "sentence_not_found";
    public const string InvalidHeadword = "invalid_headword";
    public const string InvalidSurfaceForm = "invalid_surface_form";
    public const string NoteTooLong = "note_too_long";
    public const string SurfaceFormNotInSentence = "surface_form_not_in_sentence";
    public const string LanguageMismatch = "language_mismatch";
    public const string InvalidKind = "invalid_kind";
    public const string InvalidSelection = "invalid_selection";
    public const string SelectionNotInSentence = "selection_not_in_sentence";
    public const string SentenceTextMismatch = "sentence_text_mismatch";
    public const string ExplanationUnavailable = "explanation_unavailable";
    public const string InvalidMonth = "invalid_month";
    public const string InvalidPaging = "invalid_paging";
    public const string InvalidStatus = "invalid_status";
    public const string VocabularyItemNotFound = "vocabulary_item_not_found";
    public const string EncounterNotFound = "encounter_not_found";
    public const string HeadwordTaken = "headword_taken";
    public const string InvalidText = "invalid_text";
    public const string SpeechUnavailable = "speech_unavailable";
    public const string ClipNotFound = "clip_not_found";
    public const string DemoReadOnly = "demo_read_only";
    public const string MigrationsPending = "migrations_pending";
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
            401 => Unauthenticated,
            404 => NotFound,
            413 => FileTooLarge,
            429 => RateLimited,
            >= 500 => InternalError,
            _ => RequestFailed,
        };
    }
}

internal static class Problems
{
    public static IResult DocumentNotFound() =>
        NotFound("Document not found.", ErrorCodes.DocumentNotFound);

    public static IResult SentenceNotFound() =>
        NotFound("Sentence not found.", ErrorCodes.SentenceNotFound);

    public static IResult VocabularyItemNotFound() =>
        NotFound("Vocabulary item not found.", ErrorCodes.VocabularyItemNotFound);

    public static IResult EncounterNotFound() =>
        NotFound("Encounter not found.", ErrorCodes.EncounterNotFound);

    /// <summary>409 carrying the id of the item that already has the headword (MVP_SPEC S11).</summary>
    public static IResult HeadwordTaken(string title, Guid? existingItemId) =>
        Results.Problem(
            title: title,
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ErrorCodes.HeadwordTaken,
                ["vocabularyItemId"] = existingItemId,
            });

    public static IResult SectionNotFound() =>
        NotFound("Section not found.", ErrorCodes.SectionNotFound);

    public static IResult InvalidCredentials() =>
        Results.Problem(
            title: "Wrong password.",
            statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.InvalidCredentials });

    /// <summary>The authenticated user has no row (database reset while a cookie was still valid).</summary>
    public static IResult UserNotFound() =>
        NotFound("User not found.", ErrorCodes.UserNotFound);

    public static IResult FileTooLarge(long maxBytes, int status) =>
        Results.Problem(
            title: $"The file is larger than {maxBytes / (1024 * 1024)} MB.",
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.FileTooLarge });

    public static IResult SpeechUnavailable() =>
        Results.Problem(
            title: "Pronunciation is unavailable. Try again.",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.SpeechUnavailable });

    public static IResult ClipNotFound() =>
        NotFound("Audio clip not found.", ErrorCodes.ClipNotFound);

    public static IResult ExplanationUnavailable() =>
        Results.Problem(
            title: "The explanation service is unavailable. Try again.",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.ExplanationUnavailable });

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
