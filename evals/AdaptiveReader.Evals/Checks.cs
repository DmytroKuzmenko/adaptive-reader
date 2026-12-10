using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Vocabulary;

namespace AdaptiveReader.Evals;

public sealed record CheckResult(string Name, bool Passed, string? Detail = null);

/// <summary>
/// Deterministic checks (DECISIONS D17). They decide pass or fail; the judge's score is reported next to them but
/// never overrides them.
/// </summary>
public static class Checks
{
    public const string Schema = "schema";
    public const string Headword = "headword";
    public const string PartOfSpeech = "part of speech";
    public const string ExplanationLanguage = "explanation language";
    public const string ParaphraseLanguage = "paraphrase language";

    public static IReadOnlyList<CheckResult> Run(EvalCase item, ExplanationContent? content)
    {
        if (content is null)
        {
            return [new CheckResult(Schema, false, "no valid structured output")];
        }

        var results = new List<CheckResult> { new(Schema, true) };
        var isSentence = item.ExplanationKind == ExplanationKind.Sentence;

        if (!isSentence && item.Expected.Headwords is { Count: > 0 } headwords)
        {
            var actual = NormalizeHeadword(content.Headword);
            var ok = headwords.Any(h => NormalizeHeadword(h) == actual);
            results.Add(new CheckResult(Headword, ok, ok ? null : $"got '{content.Headword}', expected {string.Join(" / ", headwords)}"));
        }

        if (!isSentence && !string.IsNullOrWhiteSpace(item.Expected.PartOfSpeech))
        {
            var ok = content.PartOfSpeech?.Contains(item.Expected.PartOfSpeech, StringComparison.OrdinalIgnoreCase) == true;
            results.Add(new CheckResult(PartOfSpeech, ok, ok ? null : $"got '{content.PartOfSpeech}', expected '{item.Expected.PartOfSpeech}'"));
        }

        var explanationScript = ScriptOf(item.ExplanationLanguage);
        var wrongFields = new[] { ("meaningInContext", content.MeaningInContext), ("translation", content.Translation), ("grammarNote", content.GrammarNote) }
            .Where(f => !string.IsNullOrWhiteSpace(f.Item2) && !IsMostly(f.Item2!, explanationScript))
            .Select(f => f.Item1)
            .ToList();
        results.Add(new CheckResult(
            ExplanationLanguage,
            wrongFields.Count == 0,
            wrongFields.Count == 0 ? null : $"{string.Join(", ", wrongFields)} not in {item.ExplanationLanguage}"));

        if (!string.IsNullOrWhiteSpace(content.TargetLanguageExplanation))
        {
            var ok = IsMostly(content.TargetLanguageExplanation, Script.Latin);
            results.Add(new CheckResult(ParaphraseLanguage, ok, ok ? null : $"paraphrase not in {item.Language}"));
        }

        return results;
    }

    /// <summary>
    /// Headwords compare after the vocabulary normalisation, without a leading article or <c>to</c>, and without
    /// <c>jemandem</c>/<c>etwas</c>/<c>sich</c>-style placeholders, so <c>der Hund</c> matches <c>Hund</c>.
    /// </summary>
    public static string NormalizeHeadword(string? value)
    {
        var words = HeadwordNormalizer.Normalize(value).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        words.RemoveAll(w => w is "jemandem" or "jemanden" or "etwas" or "sich" or "someone" or "something");
        if (words.Count > 1 && words[0] is "der" or "die" or "das" or "to" or "the" or "a" or "an")
        {
            words.RemoveAt(0);
        }
        return string.Join(' ', words);
    }

    internal enum Script
    {
        Latin,
        Cyrillic,
    }

    internal static Script ScriptOf(string language) =>
        language.Split('-')[0].ToLowerInvariant() is "ru" or "uk" or "bg" or "sr" ? Script.Cyrillic : Script.Latin;

    /// <summary>At least 80 % of the letters are in the script (names and quoted words may be in the other one).</summary>
    internal static bool IsMostly(string text, Script script)
    {
        var letters = text.Where(char.IsLetter).ToList();
        if (letters.Count == 0)
        {
            return true;
        }

        var cyrillic = letters.Count(c => c is >= 'Ѐ' and <= 'ӿ');
        var share = (double)(script == Script.Cyrillic ? cyrillic : letters.Count - cyrillic) / letters.Count;
        return share >= 0.8;
    }
}
