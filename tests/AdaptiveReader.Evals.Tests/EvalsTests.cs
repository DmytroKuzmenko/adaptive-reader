using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;

namespace AdaptiveReader.Evals.Tests;

/// <summary>DECISIONS D17: the dataset, the deterministic checks, the runner with the fake, and the report.</summary>
public class EvalsTests
{
    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AdaptiveReader.sln")))
        {
            directory = directory.Parent;
        }

        return directory!.FullName;
    }

    private static EvalCase Case(string kind = "word", string explanationLanguage = "ru", string[]? headwords = null, string? pos = "verb") => new(
        "t1", "de", explanationLanguage, kind, "Am Montag stand sie früh auf.", kind == "sentence" ? null : "stand", null, null,
        new ExpectedExplanation(headwords ?? ["aufstehen"], pos, "got up"));

    private static ExplanationContent Content(string? headword = "aufstehen", string? pos = "separable verb", string meaning = "встала", string translation = "встала", string? paraphrase = "Sie verließ das Bett.") =>
        new("stand", headword, pos, meaning, translation, paraphrase, null);

    [Fact]
    public void The_committed_dataset_loads_and_every_selection_occurs_in_its_sentence()
    {
        var dataset = Dataset.Load(Path.Combine(Root(), "evals/datasets/explanations.jsonl"));

        Assert.InRange(dataset.Cases.Count, 40, 60);
        Assert.Contains(dataset.Cases, c => c.Language == "de");
        Assert.Contains(dataset.Cases, c => c.Language == "en");
        Assert.Contains(dataset.Cases, c => c.ExplanationKind == ExplanationKind.Sentence);
        Assert.All(dataset.Cases, c => Assert.Contains(c.SelectedText, c.Sentence, StringComparison.Ordinal));
        Assert.Equal(64, dataset.Sha256.Length);
    }

    [Fact]
    public void A_good_answer_passes_every_check()
    {
        var checks = Checks.Run(Case(), Content());

        Assert.All(checks, c => Assert.True(c.Passed, c.Name));
        Assert.Equal([Checks.Schema, Checks.Headword, Checks.PartOfSpeech, Checks.ExplanationLanguage, Checks.ParaphraseLanguage], checks.Select(c => c.Name));
    }

    [Fact]
    public void Missing_output_fails_the_schema_check_only()
    {
        var check = Assert.Single(Checks.Run(Case(), null));

        Assert.Equal((Checks.Schema, false), (check.Name, check.Passed));
    }

    [Theory]
    [InlineData("stand")]
    [InlineData("aufstand")]
    public void An_inflected_or_wrong_headword_fails(string headword) =>
        Assert.False(Checks.Run(Case(), Content(headword: headword)).Single(c => c.Name == Checks.Headword).Passed);

    [Theory]
    [InlineData("die Daumen drücken", "jemandem die Daumen drücken")]
    [InlineData("der Hund", "Hund")]
    [InlineData("to give up", "give up")]
    [InlineData("sich freuen auf", "freuen auf")]
    [InlineData("  Aufstehen ", "aufstehen")]
    public void Headwords_compare_without_articles_and_placeholders(string a, string b) =>
        Assert.Equal(Checks.NormalizeHeadword(a), Checks.NormalizeHeadword(b));

    [Fact]
    public void An_explanation_in_the_wrong_language_fails_and_names_the_field()
    {
        var check = Checks.Run(Case(), Content(meaning: "She got up early.")).Single(c => c.Name == Checks.ExplanationLanguage);

        Assert.False(check.Passed);
        Assert.Contains("meaningInContext", check.Detail);
    }

    [Fact]
    public void A_quoted_foreign_word_inside_the_explanation_is_tolerated()
    {
        var checks = Checks.Run(Case(), Content(meaning: "Здесь «stand … auf» означает, что она встала с постели рано утром."));

        Assert.True(checks.Single(c => c.Name == Checks.ExplanationLanguage).Passed);
    }

    [Fact]
    public void A_paraphrase_in_the_explanation_language_instead_of_german_fails()
    {
        var checks = Checks.Run(Case(), Content(paraphrase: "Она встала рано."));

        Assert.False(checks.Single(c => c.Name == Checks.ParaphraseLanguage).Passed);
    }

    [Fact]
    public void A_sentence_case_has_no_headword_or_part_of_speech_check()
    {
        var checks = Checks.Run(Case(kind: "sentence"), Content(headword: null, pos: null));

        Assert.DoesNotContain(checks, c => c.Name is Checks.Headword or Checks.PartOfSpeech);
    }

    [Fact]
    public async Task The_runner_and_report_work_end_to_end_with_the_fake()
    {
        var dataset = Dataset.Load(Path.Combine(Root(), "evals/datasets/explanations.jsonl")) is var full
            ? full with { Cases = full.Cases.Take(6).ToList() }
            : null!;
        var pricing = new PricingOptions { Models = { ["fake-explainer"] = new ModelPrice { InputPerMillionTokens = 1, OutputPerMillionTokens = 2 } } };

        var run = await new EvalRunner(new FakeExplanationProvider(), new FakeJudge(), pricing).RunAsync(dataset, "fake", "fake-explainer", CancellationToken.None);
        var report = ReportWriter.Render(run);

        Assert.Equal(6, run.Results.Count);
        Assert.All(run.Results, r => Assert.NotNull(r.Result));
        Assert.Contains("# Explanation evaluation: fake-explainer", report);
        Assert.Contains("| Prompt version | v1 |", report);
        Assert.Contains("| Mean judge score (1–5) | 3.00 |", report);
        Assert.Contains("| Estimated cost (explanations / judge) | $", report);
        Assert.Contains("unknown (no price configured)", report); // the fake judge reports no tokens or model
        Assert.Contains("## Cases that need attention", report);
    }

    [Fact]
    public void Without_a_price_the_cost_is_reported_as_unknown()
    {
        var item = Case();
        var result = new ExplanationResult(Content(), "openai", "unpriced-model", 100, 50);
        var run = new EvalRun(
            new Dataset("x.jsonl", new string('0', 64), [item]),
            "openai",
            "unpriced-model",
            "judge",
            DateTimeOffset.UnixEpoch,
            [new CaseResult(item, result, null, Checks.Run(item, result.Content), new JudgeVerdict(5, "ok"), 1200, null, null)]);

        var report = ReportWriter.Render(run);

        Assert.Contains("| Estimated cost (explanations / judge) | unknown (no price configured) / unknown (no price configured) |", report);
        Assert.Contains("None: every case passed and scored at least 4.", report);
        Assert.Contains("| Latency p50 / p95 | 1,200 ms / 1,200 ms |", report);
    }
}
