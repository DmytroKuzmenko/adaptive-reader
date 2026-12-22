using System.Security.Claims;
using AdaptiveReader.Api.Auth;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace AdaptiveReader.Api.Endpoints;

public sealed record LoginRequest(string? Password);

public static class AuthEndpoints
{
    /// <summary>Name of the rate-limiting policy applied to the login endpoint.</summary>
    public const string LoginRateLimitPolicy = "login";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth").AllowAnonymous();

        group.MapPost("/login", Login)
            .WithName("Login")
            .RequireRateLimiting(LoginRateLimitPolicy)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // Anonymous so that a client with an expired cookie can still "log out" and get a clean state.
        group.MapPost("/logout", (Delegate)Logout)
            .WithName("Logout")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        HttpContext context,
        IOptions<AuthOptions> options,
        ILoggerFactory loggerFactory)
    {
        if (!PasswordVerifier.Matches(request.Password, options.Value.Password))
        {
            // The password is never logged.
            loggerFactory.CreateLogger("Auth").LogWarning(
                "Failed login attempt from {ClientIp}", context.Connection.RemoteIpAddress);
            return Problems.InvalidCredentials();
        }

        // Single-user deployment (D6): the password unlocks the owner account.
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, SeededUser.Id.ToString())],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true });

        return Results.NoContent();
    }

    private static async Task<IResult> Logout(HttpContext context)
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.NoContent();
    }
}
