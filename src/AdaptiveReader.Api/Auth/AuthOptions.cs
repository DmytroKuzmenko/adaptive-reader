using Microsoft.Extensions.Options;

namespace AdaptiveReader.Api.Auth;

/// <summary>The single shared password of the personal deployment (<c>Auth:Password</c>; nothing is stored in the database).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public string? Password { get; set; }
}

/// <summary>
/// Fails startup (ValidateOnStart) when the password is missing, so the application never runs unlocked.
/// Outside Development the password must also be long enough and must not be a placeholder copied from <c>.env.example</c>.
/// </summary>
internal sealed class AuthOptionsValidator(IHostEnvironment environment) : IValidateOptions<AuthOptions>
{
    public const int MinimumLength = 12;

    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        var password = options.Password;
        if (string.IsNullOrWhiteSpace(password))
        {
            return ValidateOptionsResult.Fail(
                "Auth:Password is not configured. Set the environment variable Auth__Password (AUTH_PASSWORD in .env for Docker Compose) " +
                "or, for local development, `dotnet user-secrets set \"Auth:Password\" \"<password>\" --project src/AdaptiveReader.Api`.");
        }

        if (environment.IsDevelopment())
        {
            return ValidateOptionsResult.Success;
        }

        if (password.Length < MinimumLength)
        {
            return ValidateOptionsResult.Fail($"Auth:Password must be at least {MinimumLength} characters outside Development.");
        }

        if (password.Contains("change-me", StringComparison.OrdinalIgnoreCase)
            || password.Contains("change_me", StringComparison.OrdinalIgnoreCase))
        {
            return ValidateOptionsResult.Fail("Auth:Password still contains the 'change-me' placeholder from .env.example. Choose a real password.");
        }

        return ValidateOptionsResult.Success;
    }
}
