using System.Security.Cryptography;
using System.Text;
using AdaptiveReader.Core.Vocabulary;

namespace AdaptiveReader.Core.Explanations;

/// <summary>
/// <c>SHA-256(sentenceId | kind | explanationLanguage | promptVersion | normalisedSelectedText)</c> (ARCHITECTURE §6.1).
/// Sentence-local: the same text in another sentence or document is a different key.
/// </summary>
public static class ExplanationCacheKey
{
    public static string Compute(Guid sentenceId, ExplanationKind kind, string explanationLanguage, string promptVersion, string selectedText)
    {
        var input = string.Join(
            '|',
            sentenceId.ToString("D"),
            kind.ToString(),
            explanationLanguage.Trim().ToLowerInvariant(),
            promptVersion,
            HeadwordNormalizer.Clean(selectedText));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }
}
