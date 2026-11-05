using AdaptiveReader.Core.Persistence;

namespace AdaptiveReader.Api.Endpoints;

public sealed record HealthResponse(string Status);

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/health", async (AppDbContext db, CancellationToken ct) =>
                await db.Database.CanConnectAsync(ct)
                    ? Results.Ok(new HealthResponse("ok"))
                    : Problems.DatabaseUnavailable())
            .AllowAnonymous()
            .WithName("GetHealth")
            .WithTags("Health")
            .Produces<HealthResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }
}
