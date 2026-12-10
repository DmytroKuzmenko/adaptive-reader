using System.Text.RegularExpressions;

namespace AdaptiveReader.Core.Vocabulary;

/// <summary>Headword and surface-form text rules from MVP_SPEC S10.</summary>
public static partial class HeadwordNormalizer
{
    public const int MaxLength = 100;
    public const int MaxNoteLength = 1000;

    /// <summary>Trimmed, internal whitespace collapsed to single spaces; casing kept. Used for display and storage.</summary>
    public static string Clean(string? value) => Whitespace().Replace(value ?? string.Empty, " ").Trim();

    /// <summary>The identity key: <see cref="Clean"/> plus invariant lower case, so <c>Haus</c> and <c>haus</c> are one item.</summary>
    public static string Normalize(string? value) => Clean(value).ToLowerInvariant();

    /// <summary>1–100 characters after cleaning and at least one letter.</summary>
    public static bool IsValidHeadword(string cleaned) =>
        cleaned.Length is >= 1 and <= MaxLength && cleaned.Any(char.IsLetter);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
