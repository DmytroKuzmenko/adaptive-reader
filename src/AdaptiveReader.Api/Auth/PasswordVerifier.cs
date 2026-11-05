using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace AdaptiveReader.Api.Auth;

/// <summary>
/// Checks a submitted password against the configured one in constant time and derives the session stamp that ties
/// every cookie to the current password (rotating the password therefore signs every session out).
/// </summary>
public sealed class PasswordVerifier
{
    private const int MaxPasswordLength = 1024;

    private readonly byte[] _expectedHash;
    private readonly byte[] _stamp;

    public PasswordVerifier(IOptions<AuthOptions> options)
    {
        var password = options.Value.Password
            ?? throw new InvalidOperationException("Auth:Password is not configured.");
        _expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));

        // HMAC keyed with the password: reveals nothing about it and changes whenever the password changes.
        _stamp = HMACSHA256.HashData(Encoding.UTF8.GetBytes(password), "adaptive-reader:session-stamp:v1"u8);
        SessionStamp = Convert.ToHexString(_stamp);
    }

    /// <summary>Stored (inside the encrypted cookie) when a session starts and checked on every request.</summary>
    public string SessionStamp { get; }

    /// <summary>Both sides are hashed first so the comparison takes the same time whatever the length or content.</summary>
    public bool Verify(string? candidate)
    {
        var tooLong = candidate is not null && candidate.Length > MaxPasswordLength;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(tooLong ? string.Empty : candidate ?? string.Empty));
        var equal = CryptographicOperations.FixedTimeEquals(hash, _expectedHash);
        return equal && candidate is not null && !tooLong;
    }

    public bool IsCurrentStamp(string? stamp) =>
        stamp is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stamp), Encoding.UTF8.GetBytes(SessionStamp));
}
