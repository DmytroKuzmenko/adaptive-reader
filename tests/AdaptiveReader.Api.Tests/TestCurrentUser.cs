using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Http;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Test-only <see cref="ICurrentUser"/>: acts as the user named in the <c>X-Test-User</c> request header and as the
/// seeded user when the header is absent, so existing tests are unaffected. Lets tests exercise ownership isolation
/// with real second users before authentication exists.
/// </summary>
public sealed class HeaderCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string HeaderName = "X-Test-User";

    public Guid Id
    {
        get
        {
            var header = accessor.HttpContext?.Request.Headers[HeaderName].FirstOrDefault();
            return Guid.TryParse(header, out var id) ? id : SeededUser.Id;
        }
    }
}
