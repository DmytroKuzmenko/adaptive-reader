using System.Text;
using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Explanations;

/// <summary>
/// Prompt version 1. Change <see cref="Version"/> whenever the prompt text or the output schema changes: it is part
/// of the cache key and stored on every explanation (ARCHITECTURE §6.1).
/// </summary>
public static class ExplanationPrompts
{
    public const string Version = "v1";

    public const int MaxOutputTokens = 400;

    /// <summary>The output schema (JSON Schema, strict-mode compatible): every field required, optional ones nullable.</summary>
    public const string JsonSchema = """
        {
          "type": "object",
          "properties": {
            "headword": { "type": ["string", "null"] },
            "partOfSpeech": { "type": ["string", "null"] },
            "meaningInContext": { "type": "string" },
            "translation": { "type": "string" },
            "targetLanguageExplanation": { "type": ["string", "null"] },
            "grammarNote": { "type": ["string", "null"] }
          },
          "required": ["headword", "partOfSpeech", "meaningInContext", "translation", "targetLanguageExplanation", "grammarNote"],
          "additionalProperties": false
        }
        """;

    public static string System(ExplanationRequest request)
    {
        var target = LanguageName(request.TargetLanguage.ToCode());
        var explanation = LanguageName(request.ExplanationLanguage);
        return $$"""
            You help a learner who reads {{target}} texts. Explain only the selected {{KindName(request.Kind)}}, exactly as it is used in the given sentence. The sentence is context; do not explain or translate the rest of it{{(request.Kind == ExplanationKind.Sentence ? " (here the selection is the whole sentence)" : "")}}.

            Answer with one JSON object and nothing else:
            - headword: the dictionary form of the selection ({{HeadwordRule(request)}}). null for a sentence.
            - partOfSpeech: a short label in English such as "noun, masculine", "verb", "separable verb", "adjective", "idiom". null for a sentence.
            - meaningInContext: in {{explanation}}: what the selection means in this sentence, at most two short sentences.
            - translation: in {{explanation}}: a translation of the selection only (a word for a word, a phrase for a phrase).
            - targetLanguageExplanation: in {{target}}, not in {{explanation}}: a simple paraphrase of the selection (level B1), or null if it would only repeat it.
            - grammarNote: in {{explanation}}: one short note when grammar matters here (case, separable prefix, tense, word order, idiom); otherwise null.

            Do not invent context that is not in the text. Keep every field short.

            """;
    }

    public static string User(ExplanationRequest request)
    {
        var text = new StringBuilder();
        text.Append("Selection (").Append(KindName(request.Kind)).Append("): ").AppendLine(request.SelectedText);
        if (!string.IsNullOrEmpty(request.Context.Previous))
        {
            text.Append("Previous sentence: ").AppendLine(request.Context.Previous);
        }

        text.Append("Sentence: ").AppendLine(request.Context.Sentence);
        if (!string.IsNullOrEmpty(request.Context.Next))
        {
            text.Append("Next sentence: ").AppendLine(request.Context.Next);
        }

        return text.ToString();
    }

    /// <summary>English names for prompt text; unknown tags are passed through (the model understands BCP-47).</summary>
    public static string LanguageName(string tag) => tag.Split('-')[0].ToLowerInvariant() switch
    {
        "de" => "German",
        "en" => "English",
        "ru" => "Russian",
        "uk" => "Ukrainian",
        "pl" => "Polish",
        "fr" => "French",
        "es" => "Spanish",
        _ => tag,
    };

    private static string KindName(ExplanationKind kind) => kind switch
    {
        ExplanationKind.Word => "word",
        ExplanationKind.Phrase => "phrase",
        _ => "sentence",
    };

    private static string HeadwordRule(ExplanationRequest request) => request.TargetLanguage == DocumentLanguage.De
        ? "infinitive for verbs, including the separable prefix; nominative singular without article for nouns; base form for adjectives; the idiom in its usual form for phrases"
        : "base form for verbs and adjectives, singular for nouns, the idiom in its usual form for phrases";
}
