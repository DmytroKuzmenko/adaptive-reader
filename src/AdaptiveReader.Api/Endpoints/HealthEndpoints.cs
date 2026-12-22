using AdaptiveReader.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Api.Endpoints;

/// <param name="AppliedMigrations">How many migrations the database has; with none pending it matches the code.</param>
public sealed record HealthResponse(string Status, int AppliedMigrations);

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/health", Check)
            .WithName("GetHealth")
            .AllowAnonymous()
            .WithTags("Health")
            .Produces<HealthResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    /// <summary>
    /// The database is reachable and its schema matches the code. A deployment that skipped <c>--migrate</c> answers
    /// 503 <c>migrations_pending</c> instead of failing on the first query that touches a new column.
    /// </summary>
    private static async Task<IResult> Check(AppDbContext db, CancellationToken ct)
    {
        if (!await db.Database.CanConnectAsync(ct))
        {
            return Problems.DatabaseUnavailable();
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            return Results.Problem(
                title: $"{pending.Count} database migration(s) not applied; run the app with --migrate.",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.MigrationsPending, ["pendingMigrations"] = pending });
        }

        var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).Count();
        return Results.Ok(new HealthResponse("ok", applied));
    }
}
