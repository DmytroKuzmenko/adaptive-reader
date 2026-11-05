using AdaptiveReader.Api.Auth;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Api.Endpoints;

public sealed record LoginRequest(string? Password);

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");
        group.AllowAnonymous();

        group.MapPost("/login", Login)
            .WithName("Login")
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireRateLimiting(AuthSetup.LoginRateLimitPolicy);

        // Anonymous on purpose: signing out with an already expired session must still succeed.
        group.MapPost("/logout", Logout)
            .WithName("Logout")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        HttpContext http,
        PasswordVerifier verifier,
        AppDbContext db,
        ILoggerFactory loggerFactory,
        IConfiguration configuration,
        IHostEnvironment environment,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Auth");
        if (!verifier.Verify(request.Password))
        {
            // Never log the submitted value. The same generic answer is given for a wrong, empty or oversized password.
            logger.LogWarning("Failed login from {ClientIp}", http.Connection.RemoteIpAddress);
            return Problems.Unauthorized("Sign-in failed.", ErrorCodes.InvalidCredentials);
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == SeededUser.Id, ct);
        if (user is null)
        {
            logger.LogError("Login refused: the user row does not exist. Run the --migrate step.");
            return Problems.NotInitialized();
        }

        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            AllowRefresh = true,
            IssuedUtc = DateTimeOffset.UtcNow,
            ExpiresUtc = DateTimeOffset.UtcNow.Add(AuthSetup.SessionLifetime),
        };
        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            AuthSetup.CreatePrincipal(user.Id, verifier),
            properties);

        logger.LogInformation("Signed in from {ClientIp}", http.Connection.RemoteIpAddress);
        return Results.Ok(MeEndpoints.ToResponse(user, configuration, environment));
    }

    // The extra parameter keeps this a typed route handler (a lone HttpContext parameter would bind as a RequestDelegate).
    private static async Task<IResult> Logout(HttpContext http, ILoggerFactory loggerFactory)
    {
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        loggerFactory.CreateLogger("Auth").LogInformation("Signed out");
        return Results.NoContent();
    }
}
