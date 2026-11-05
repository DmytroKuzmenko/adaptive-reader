using AdaptiveReader.Api.Auth;
using Microsoft.Extensions.Options;

namespace AdaptiveReader.Api.Tests;

/// <summary>No host or database: the comparison and the session stamp in isolation.</summary>
public class PasswordVerifierTests
{
    private static PasswordVerifier For(string password) => new(Options.Create(new AuthOptions { Password = password }));

    [Fact]
    public void Only_the_exact_password_verifies()
    {
        var verifier = For("correct-horse-battery-staple");

        Assert.True(verifier.Verify("correct-horse-battery-staple"));
        Assert.False(verifier.Verify("correct-horse-battery-stapl"));
        Assert.False(verifier.Verify("Correct-horse-battery-staple"));
        Assert.False(verifier.Verify("correct-horse-battery-staple "));
        Assert.False(verifier.Verify(""));
        Assert.False(verifier.Verify(null));
        Assert.False(verifier.Verify(new string('a', 100_000)));
    }

    [Fact]
    public void Unicode_passwords_are_compared_exactly()
    {
        var verifier = For("Größe-Länge-über-12");

        Assert.True(verifier.Verify("Größe-Länge-über-12"));
        Assert.False(verifier.Verify("Grosse-Lange-uber-12"));
    }

    [Fact]
    public void The_session_stamp_is_stable_per_password_and_differs_between_passwords()
    {
        var first = For("first-password-123");
        var again = For("first-password-123");
        var other = For("other-password-123");

        Assert.Equal(first.SessionStamp, again.SessionStamp);
        Assert.NotEqual(first.SessionStamp, other.SessionStamp);
        Assert.True(first.IsCurrentStamp(again.SessionStamp));
        Assert.False(first.IsCurrentStamp(other.SessionStamp));
        Assert.False(first.IsCurrentStamp(null));
        Assert.False(first.IsCurrentStamp(string.Empty));
    }

    [Fact]
    public void The_stamp_does_not_contain_the_password()
    {
        var verifier = For("first-password-123");

        Assert.DoesNotContain("first-password", verifier.SessionStamp, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_missing_password_cannot_be_turned_into_a_verifier()
    {
        Assert.Throws<InvalidOperationException>(() => new PasswordVerifier(Options.Create(new AuthOptions())));
    }
}
