using System.Text;
using System.Text.Json;

namespace AdaptiveReader.Core.Explanations;

/// <summary>Turns model output into <see cref="ExplanationContent"/>, and reads fields from output still being streamed.</summary>
public static class ExplanationContentParser
{
    /// <summary>The fields of <see cref="ExplanationPrompts.JsonSchema"/> in display order.</summary>
    public static readonly IReadOnlyList<string> FieldNames =
        ["headword", "partOfSpeech", "meaningInContext", "translation", "targetLanguageExplanation", "grammarNote"];

    /// <summary>
    /// Validates the complete output. Unknown fields are ignored; a missing or empty <c>meaningInContext</c> or
    /// <c>translation</c> makes the output invalid (null). For a sentence, headword and part of speech are dropped.
    /// </summary>
    public static ExplanationContent? TryParse(string output, ExplanationKind kind, string selectedText)
    {
        var json = StartOfObject(output);
        if (json is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string? Field(string name) =>
                document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? NullIfBlank(value.GetString())
                    : null;

            var meaning = Field("meaningInContext");
            var translation = Field("translation");
            if (meaning is null || translation is null)
            {
                return null;
            }

            var isSentence = kind == ExplanationKind.Sentence;
            return new ExplanationContent(
                selectedText,
                isSentence ? null : Field("headword"),
                isSentence ? null : Field("partOfSpeech"),
                meaning,
                translation,
                Field("targetLanguageExplanation"),
                Field("grammarNote"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The top-level string or null fields that are already complete in a partial JSON document, in output order.
    /// A string is complete once its closing quote has arrived; partial values are never returned.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string?>> CompleteFields(string partialOutput)
    {
        var fields = new List<KeyValuePair<string, string?>>();
        var json = StartOfObject(partialOutput);
        if (json is null)
        {
            return fields;
        }

        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json), isFinalBlock: false, state: default);
        string? property = null;
        try
        {
            while (reader.Read())
            {
                if (reader.CurrentDepth != 1)
                {
                    continue;
                }

                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        property = reader.GetString();
                        break;
                    case JsonTokenType.String when property is not null:
                        fields.Add(new(property, NullIfBlank(reader.GetString())));
                        property = null;
                        break;
                    case JsonTokenType.Null when property is not null:
                        fields.Add(new(property, null));
                        property = null;
                        break;
                    default:
                        property = null;
                        break;
                }
            }
        }
        catch (JsonException)
        {
            // Malformed output: report what was complete before it; validation of the whole output decides later.
        }

        return fields;
    }

    /// <summary>Models sometimes put a code fence or a sentence before the object; the object starts at the first brace.</summary>
    private static string? StartOfObject(string output)
    {
        var start = output.IndexOf('{', StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var json = output[start..];
        var end = json.LastIndexOf('}');
        // A trailing code fence after the closing brace would make a complete document unparsable.
        return end >= 0 && json[(end + 1)..].Trim().Trim('`').Length == 0 ? json[..(end + 1)] : json;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
