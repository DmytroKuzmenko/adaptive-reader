namespace AdaptiveReader.Api.Auth;

/// <summary>Single-password authentication (DECISIONS D6). Bound from the <c>Auth</c> configuration section.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>The one password that unlocks the app. Comes from user secrets or the <c>Auth__Password</c> variable.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Login attempts allowed per client IP per minute (MVP_SPEC S14).</summary>
    public int LoginPermitLimit { get; set; } = 5;

    /// <summary>
    /// Where the data-protection keys that sign the auth cookie are kept. Unset means the framework default
    /// (the user profile), which is fine on a development machine but is lost when a container is recreated,
    /// signing everyone out. The container image sets it to a mounted volume.
    /// </summary>
    public string? KeysDirectory { get; set; }
}
