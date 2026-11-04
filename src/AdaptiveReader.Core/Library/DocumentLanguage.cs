namespace AdaptiveReader.Core.Library;

/// <summary>The target language of a document: the language of the text being read.</summary>
public enum DocumentLanguage
{
    De = 0,
    En = 1,
}

public static class DocumentLanguageExtensions
{
    public static string ToCode(this DocumentLanguage language) => language switch
    {
        DocumentLanguage.De => "de",
        DocumentLanguage.En => "en",
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown document language."),
    };

    /// <summary>Parses the exact lowercase codes <c>de</c> and <c>en</c>.</summary>
    public static bool TryFromCode(string? code, out DocumentLanguage language)
    {
        switch (code)
        {
            case "de":
                language = DocumentLanguage.De;
                return true;
            case "en":
                language = DocumentLanguage.En;
                return true;
            default:
                language = default;
                return false;
        }
    }

    public static DocumentLanguage FromCode(string code) =>
        TryFromCode(code, out var language)
            ? language
            : throw new FormatException($"'{code}' is not a supported document language code.");
}
