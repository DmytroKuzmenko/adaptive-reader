using System.Security.Cryptography;
using System.Text;

namespace AdaptiveReader.Api.Auth;

public static class PasswordVerifier
{
    /// <summary>
    /// Constant-time comparison. Both values are hashed first so that the comparison time depends neither on
    /// where the strings differ nor on the length of the configured password.
    /// </summary>
    public static bool Matches(string? candidate, string configured)
    {
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(candidate ?? string.Empty));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(configured));
        return CryptographicOperations.FixedTimeEquals(a, b) && !string.IsNullOrEmpty(configured);
    }
}
