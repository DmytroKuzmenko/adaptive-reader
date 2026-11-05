using System.Text.RegularExpressions;

namespace AdaptiveReader.Core.Users;

/// <summary>
/// The user's explanation language setting (MVP_SPEC S15): a BCP-47 language tag of 2 to 10 characters such as
/// <c>en</c>, <c>uk</c> or <c>pt-br</c>. Stored lower-case so that <c>EN</c> and <c>en</c> are the same setting
/// (it later feeds explanation cache keys).
/// </summary>
public static partial class ExplanationLanguage
{
    public const int MinLength = 2;
    public const int MaxLength = 10;
    public const string Default = "en";

    // A 2-3 letter language subtag followed by alphanumeric subtags of 2-8 characters separated by hyphens.
    [GeneratedRegex("^[a-z]{2,3}(-[a-z0-9]{2,8})*$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        var candidate = value?.Trim().ToLowerInvariant();
        if (candidate is null || candidate.Length < MinLength || candidate.Length > MaxLength || !Pattern().IsMatch(candidate))
        {
            return false;
        }

        normalized = candidate;
        return true;
    }
}
