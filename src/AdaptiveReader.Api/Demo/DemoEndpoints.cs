using System.Security.Claims;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace AdaptiveReader.Api.Demo;

/// <summary>Whether this instance is the public demo (S17).</summary>
public sealed record DemoInfoResponse(bool Enabled, string? RepositoryUrl);

public static class DemoEndpoints
{
    public static IEndpointRouteBuilder MapDemoEndpoints(this IEndpointRouteBuilder app)
    {
        // Anonymous: the login page asks before anyone is signed in.
        app.MapGet("/api/demo", (DemoOptions demo) => Results.Ok(new DemoInfoResponse(demo.Enabled, demo.Enabled ? demo.RepositoryUrl : null)))
            .WithName("GetDemoInfo")
            .WithTags("Demo")
            .AllowAnonymous()
            .Produces<DemoInfoResponse>();

        // A visitor enters the demo without a password; everything they can do is read-only (DemoMode).
        app.MapPost("/api/auth/demo", async (DemoOptions demo, HttpContext context) =>
            {
                if (!demo.Enabled)
                {
                    return Results.Problem(statusCode: StatusCodes.Status404NotFound);
                }

                var identity = new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, SeededUser.Id.ToString())],
                    CookieAuthenticationDefaults.AuthenticationScheme);
                await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = false });
                return Results.NoContent();
            })
            .WithName("EnterDemo")
            .WithTags("Demo")
            .AllowAnonymous()
            .RequireRateLimiting(AuthEndpoints.LoginRateLimitPolicy)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
