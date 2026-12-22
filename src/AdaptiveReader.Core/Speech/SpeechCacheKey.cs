using System.Security.Cryptography;
using System.Text;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Vocabulary;

namespace AdaptiveReader.Core.Speech;

/// <summary>
/// <c>SHA-256(provider | voice | language | normalisedText)</c> (MVP_SPEC S13): whitespace is trimmed and collapsed,
/// casing is kept because it can change pronunciation (<c>IT</c> vs <c>it</c>).
/// </summary>
public static class SpeechCacheKey
{
    public static string Normalize(string? text) => HeadwordNormalizer.Clean(text);

    public static string Compute(string provider, string voice, DocumentLanguage language, string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('|', provider, voice, language.ToCode(), Normalize(text)))));
}
