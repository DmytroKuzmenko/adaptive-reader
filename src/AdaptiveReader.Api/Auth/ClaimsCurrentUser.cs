using System.Security.Claims;
using AdaptiveReader.Core.Users;

namespace AdaptiveReader.Api.Auth;

/// <summary>The user id comes from the authenticated cookie principal; endpoints that use it require authentication.</summary>
public sealed class ClaimsCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid Id
    {
        get
        {
            var value = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var id)
                ? id
                : throw new InvalidOperationException("There is no authenticated user. The endpoint must require authorization.");
        }
    }
}
