using AdaptiveReader.Core.Explanations;

namespace AdaptiveReader.Core.Tests;

/// <summary>MVP_SPEC S12 and ARCHITECTURE §6.1: context capping, cache key, output validation, streamed fields.</summary>
public class ExplanationContextTests
{
    [Fact]
    public void Short_context_keeps_both_neighbours()
    {
        var context = ExplanationContext.Build("Vorher.", "Er ging.", "Nachher.", "ging");

        Assert.Equal("Vorher. Er ging. Nachher.", context.Text);
    }

    [Fact]
    public void The_next_sentence_is_dropped_first_then_the_previous()
    {
        var sentence = new string('s', 1000);
        var withoutNext = ExplanationContext.Build(new string('p', 900), sentence, new string('n', 900), "s");
        Assert.NotNull(withoutNext.Previous);
        Assert.Null(withoutNext.Next);

        var onlySentence = ExplanationContext.Build(new string('p', 1500), sentence, "Next.", "s");
        Assert.Null(onlySentence.Previous);
        Assert.Null(onlySentence.Next);
        Assert.Equal(sentence, onlySentence.Text);
    }

    [Fact]
    public void A_sentence_over_the_cap_is_cut_to_a_window_around_the_selection()
    {
        var sentence = new string('a', 3000) + " ZIEL " + new string('b', 3000);

        var context = ExplanationContext.Build(null, sentence, null, "ZIEL");

        Assert.Equal(ExplanationContext.MaxLength, context.Text.Length);
        Assert.Contains("ZIEL", context.Sentence);
    }
}

public class ExplanationCacheKeyTests
{
    private static readonly Guid Sentence = Guid.Parse("01a26000-0000-7000-8000-000000000001");

    private static string Key(Guid? sentence = null, ExplanationKind kind = ExplanationKind.Word, string language = "ru", string version = "v1", string text = "ging") =>
        ExplanationCacheKey.Compute(sentence ?? Sentence, kind, language, version, text);

    [Fact]
    public void Key_is_stable_and_ignores_surrounding_whitespace_and_language_tag_case()
    {
        Assert.Equal(Key(), Key(text: "  ging "));
        Assert.Equal(Key(), Key(language: "RU"));
        Assert.Equal(64, Key().Length);
    }

    [Fact]
    public void Key_changes_with_every_input()
    {
        var keys = new[]
        {
            Key(),
            Key(sentence: Guid.Parse("01a26000-0000-7000-8000-000000000002")),
            Key(kind: ExplanationKind.Phrase),
            Key(language: "en"),
            Key(version: "v2"),
            Key(text: "Ging"),
        };

        Assert.Equal(keys.Length, keys.Distinct().Count());
    }
}

public class ExplanationContentParserTests
{
    private const string Valid = """
        {"headword":"gehen","partOfSpeech":"verb","meaningInContext":"went","translation":"шёл","targetLanguageExplanation":null,"grammarNote":"Präteritum","extra":1}
        """;

    [Fact]
    public void Valid_output_is_parsed_and_unknown_fields_are_ignored()
    {
        var content = ExplanationContentParser.TryParse(Valid, ExplanationKind.Word, "ging");

        Assert.Equal(new ExplanationContent("ging", "gehen", "verb", "went", "шёл", null, "Präteritum"), content);
    }

    [Theory]
    [InlineData("""{"headword":"x","translation":"y"}""")]
    [InlineData("""{"meaningInContext":"x","translation":"   "}""")]
    [InlineData("""{"meaningInContext":"x","translation":5}""")]
    [InlineData("""{"meaningInContext":"x","translation":"y" """)]
    [InlineData("""["not","an","object"]""")]
    [InlineData("I cannot help with that.")]
    public void Missing_or_invalid_required_fields_make_the_output_invalid(string output) =>
        Assert.Null(ExplanationContentParser.TryParse(output, ExplanationKind.Word, "x"));

    [Fact]
    public void A_code_fence_or_preamble_around_the_object_is_tolerated()
    {
        var fenced = "Here you go:\n```json\n" + Valid + "\n```";

        Assert.NotNull(ExplanationContentParser.TryParse(fenced, ExplanationKind.Word, "ging"));
    }

    [Fact]
    public void A_sentence_explanation_has_no_headword_or_part_of_speech()
    {
        var content = ExplanationContentParser.TryParse(Valid, ExplanationKind.Sentence, "Er ging.");

        Assert.Null(content!.Headword);
        Assert.Null(content.PartOfSpeech);
        Assert.Equal("Er ging.", content.SelectedText);
    }

    [Fact]
    public void Only_complete_fields_are_reported_while_streaming()
    {
        const string partial = """{"headword":"gehen","partOfSpeech":null,"meaningInContext":"went to\"wa""";

        var fields = ExplanationContentParser.CompleteFields(partial);

        Assert.Equal(
            [new KeyValuePair<string, string?>("headword", "gehen"), new KeyValuePair<string, string?>("partOfSpeech", null)],
            fields);
    }

    [Fact]
    public void Complete_fields_grow_with_the_stream_and_keep_escapes()
    {
        var stream = """{"headword":"gehen","meaningInContext":"\"went\" – über","translation":"шёл"}""";

        var counts = Enumerable.Range(1, stream.Length).Select(n => ExplanationContentParser.CompleteFields(stream[..n]).Count).ToList();

        Assert.Equal(counts.Order(), counts); // never shrinks
        var all = ExplanationContentParser.CompleteFields(stream);
        Assert.Equal("\"went\" – über", all.Single(f => f.Key == "meaningInContext").Value);
        Assert.Equal(3, all.Count);
    }

    [Fact]
    public void Nested_values_do_not_produce_fields()
    {
        var fields = ExplanationContentParser.CompleteFields("""{"meta":{"headword":"x"},"translation":"y"}""");

        Assert.Equal([new KeyValuePair<string, string?>("translation", "y")], fields);
    }
}
