using System.Text.RegularExpressions;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Api.Endpoints;

/// <summary>Which provider-backed features the UI may offer (MVP_SPEC S15).</summary>
public sealed record FeaturesResponse(bool Explanations, bool Speech);

public sealed record MeResponse(Guid Id, string ExplanationLanguage, FeaturesResponse Features);

public sealed record UpdateSettingsRequest(string? ExplanationLanguage);

public static partial class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me").WithTags("Me");

        group.MapGet("/", GetMe)
            .WithName("GetMe")
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPut("/settings", UpdateSettings)
            .WithName("UpdateSettings")
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return app;
    }

    private static async Task<IResult> GetMe(AppDbContext db, ICurrentUser currentUser, ExplanationAvailability explanations, SpeechAvailability speech, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == currentUser.Id, ct);
        return user is null ? Problems.UserNotFound() : Results.Ok(ToResponse(user, explanations, speech));
    }

    private static async Task<IResult> UpdateSettings(
        UpdateSettingsRequest request,
        AppDbContext db,
        ICurrentUser currentUser,
        ExplanationAvailability explanations,
        SpeechAvailability speech,
        CancellationToken ct)
    {
        var language = request.ExplanationLanguage?.Trim();
        if (language is null || !IsLanguageTag(language))
        {
            return Problems.BadRequest(
                "Explanation language must be a language tag such as 'en', 'ru', or 'de'.",
                ErrorCodes.InvalidExplanationLanguage);
        }

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == currentUser.Id, ct);
        if (user is null)
        {
            return Problems.UserNotFound();
        }

        user.ExplanationLanguage = language;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToResponse(user, explanations, speech));
    }

    /// <summary>A BCP-47-shaped tag of 2–10 characters (MVP_SPEC S15): a 2–3 letter language and optional subtags.</summary>
    public static bool IsLanguageTag(string value) =>
        value.Length is >= 2 and <= 10 && LanguageTag().IsMatch(value);

    private static MeResponse ToResponse(User user, ExplanationAvailability explanations, SpeechAvailability speech) =>
        new(user.Id, user.ExplanationLanguage, new FeaturesResponse(explanations.IsAvailable, speech.IsAvailable));

    [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$")]
    private static partial Regex LanguageTag();
}
