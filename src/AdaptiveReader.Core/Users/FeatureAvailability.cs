namespace AdaptiveReader.Core.Users;

/// <summary>
/// The rule behind <c>features</c> in <c>GET /api/me</c> (MVP_SPEC S15, ARCHITECTURE 6.3): a feature is available when
/// a provider is configured and it is a real one, or when it is the fake and the environment is Development.
/// A deployment without keys must not show buttons that cannot work.
/// </summary>
public static class FeatureAvailability
{
    public const string FakeProvider = "Fake";

    public static bool IsAvailable(string? providerType, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(providerType))
        {
            return false;
        }

        return isDevelopment || !string.Equals(providerType.Trim(), FakeProvider, StringComparison.OrdinalIgnoreCase);
    }
}
