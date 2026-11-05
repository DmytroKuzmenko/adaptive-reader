using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Api.Endpoints;

public sealed record FeaturesResponse(bool Explanations, bool Speech);

public sealed record MeResponse(Guid Id, string ExplanationLanguage, FeaturesResponse Features);

public sealed record UpdateSettingsRequest(string? ExplanationLanguage);

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me")
            .WithTags("Me")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/", GetMe)
            .WithName("GetMe")
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPut("/settings", UpdateSettings)
            .WithName("UpdateSettings")
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    internal static MeResponse ToResponse(User user, IConfiguration configuration, IHostEnvironment environment)
    {
        // Slices 8 and 9 add the providers and their configuration; until then the keys are absent, so both features are off.
        var development = environment.IsDevelopment();
        return new MeResponse(
            user.Id,
            user.ExplanationLanguage,
            new FeaturesResponse(
                FeatureAvailability.IsAvailable(configuration["Providers:Explanation:Type"], development),
                FeatureAvailability.IsAvailable(configuration["Providers:Speech:Type"], development)));
    }

    private static async Task<IResult> GetMe(
        ICurrentUser currentUser,
        AppDbContext db,
        IConfiguration configuration,
        IHostEnvironment environment,
        CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == currentUser.Id, ct);
        return user is null ? Problems.NotInitialized() : Results.Ok(ToResponse(user, configuration, environment));
    }

    private static async Task<IResult> UpdateSettings(
        UpdateSettingsRequest request,
        ICurrentUser currentUser,
        AppDbContext db,
        IConfiguration configuration,
        IHostEnvironment environment,
        CancellationToken ct)
    {
        if (!ExplanationLanguage.TryNormalize(request.ExplanationLanguage, out var language))
        {
            return Problems.BadRequest(
                "Explanation language must be a language tag of 2 to 10 characters, for example 'en', 'de', 'uk' or 'pt-br'.",
                ErrorCodes.InvalidExplanationLanguage);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == currentUser.Id, ct);
        if (user is null)
        {
            return Problems.NotInitialized();
        }

        user.ExplanationLanguage = language;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToResponse(user, configuration, environment));
    }
}
