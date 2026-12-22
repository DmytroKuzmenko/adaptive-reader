using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Evals;

/// <summary>One line of <c>evals/datasets/explanations.jsonl</c>. Texts are synthetic (DECISIONS D13).</summary>
public sealed record EvalCase(
    string Id,
    string Language,
    string ExplanationLanguage,
    string Kind,
    string Sentence,
    string? Selection,
    string? Previous,
    string? Next,
    ExpectedExplanation Expected)
{
    public ExplanationKind ExplanationKind => Enum.Parse<ExplanationKind>(Kind, ignoreCase: true);

    /// <summary>A sentence case selects the whole sentence.</summary>
    public string SelectedText => ExplanationKind == ExplanationKind.Sentence ? Sentence : Selection ?? string.Empty;

    /// <summary>The same request the reader would send, built with the production context rules.</summary>
    public ExplanationRequest ToRequest() => new(
        DocumentLanguageExtensions.FromCode(Language),
        ExplanationLanguage,
        ExplanationKind,
        SelectedText,
        ExplanationContext.Build(Previous, Sentence, Next, SelectedText),
        ExplanationPrompts.Version);
}

/// <param name="Headwords">Acceptable dictionary forms; empty for a sentence.</param>
/// <param name="PartOfSpeech">A keyword the label must contain (<c>verb</c>, <c>noun</c>); empty to skip the check.</param>
/// <param name="Meaning">The reference meaning in English, for the judge.</param>
public sealed record ExpectedExplanation(IReadOnlyList<string>? Headwords, string? PartOfSpeech, string Meaning);

public sealed record Dataset(string Path, string Sha256, IReadOnlyList<EvalCase> Cases)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Dataset Load(string path)
    {
        var text = File.ReadAllText(path);
        var cases = new List<EvalCase>();
        foreach (var (line, number) in text.Split('\n').Select((l, i) => (l.Trim(), i + 1)))
        {
            if (line.Length == 0)
            {
                continue;
            }

            var item = JsonSerializer.Deserialize<EvalCase>(line, Json)
                ?? throw new InvalidDataException($"{path}:{number}: empty case.");
            Validate(item, $"{path}:{number}");
            cases.Add(item);
        }

        var duplicate = cases.GroupBy(c => c.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidDataException($"{path}: duplicate case id '{duplicate.Key}'.");
        }

        return new Dataset(path, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), cases);
    }

    private static void Validate(EvalCase item, string where)
    {
        if (!DocumentLanguageExtensions.TryFromCode(item.Language, out _))
        {
            throw new InvalidDataException($"{where}: language must be de or en.");
        }

        if (!Enum.TryParse<ExplanationKind>(item.Kind, ignoreCase: true, out var kind))
        {
            throw new InvalidDataException($"{where}: unknown kind '{item.Kind}'.");
        }

        if (kind != ExplanationKind.Sentence && (string.IsNullOrEmpty(item.Selection) || !item.Sentence.Contains(item.Selection, StringComparison.Ordinal)))
        {
            throw new InvalidDataException($"{where}: the selection must occur in the sentence.");
        }
    }
}
