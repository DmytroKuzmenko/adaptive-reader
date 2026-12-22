using System.Security.Claims;
using AdaptiveReader.Core.Users;

namespace AdaptiveReader.Api.Auth;

/// <summary>
/// The current user taken from the authentication cookie. Every endpoint that reaches module code requires an
/// authenticated principal (fallback authorization policy), so a missing or malformed claim is a programming error.
/// </summary>
public sealed class ClaimsCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid Id
    {
        get
        {
            var value = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var id)
                ? id
                : throw new InvalidOperationException("No authenticated user on this request.");
        }
    }
}
