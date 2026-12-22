using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S12 and S15 with the fake provider.</summary>
[Collection(ApiCollection.Name)]
public sealed class ExplanationEndpointsTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _documents = [];

    private HttpClient Client => fixture.CreateClient();

    private FakeExplanationProvider Fake => fixture.Factory.Services.GetRequiredService<FakeExplanationProvider>();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Documents.Where(d => _documents.Contains(d.Id)).ExecuteDeleteAsync();
    }

    private async Task<(Guid DocumentId, SectionResponse Section)> ImportAsync(string text, string language = "de")
    {
        var created = await Client.PostAsJsonAsync("/api/documents", new { language, text });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!.Id;
        _documents.Add(id);
        var document = (await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{id}"))!;
        return (id, (await Client.GetFromJsonAsync<SectionResponse>($"/api/documents/{id}/sections/{document.Sections[0].Id}"))!);
    }

    private static string Unique() => $"Der Hund {Guid.NewGuid():N} ging nach Hause. Es regnete stark.";

    private Task<HttpResponseMessage> ExplainAsync(object body, HttpClient? client = null) =>
        (client ?? Client).PostAsJsonAsync("/api/explanations", body);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    private async Task<int> StoredCountAsync(Guid sentenceId)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().GeneratedExplanations.CountAsync(e => e.SentenceId == sentenceId);
    }

    [Fact]
    public async Task The_second_identical_request_is_served_from_storage()
    {
        var (_, section) = await ImportAsync(Unique());
        var body = new { sentenceId = section.Sentences[0].Id, selectedText = "ging", kind = "word" };
        var calls = Fake.Calls;

        var first = (await (await ExplainAsync(body)).Content.ReadFromJsonAsync<ExplanationResponse>())!;
        var second = (await (await ExplainAsync(body)).Content.ReadFromJsonAsync<ExplanationResponse>())!;

        Assert.False(first.Cached);
        Assert.True(second.Cached);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(calls + 1, Fake.Calls);
        Assert.Equal(("ging", "fake", "fake-explainer", "v1", "word"), (first.SelectedText, first.Provider, first.Model, first.PromptVersion, first.Kind));
        Assert.Contains("ging", first.MeaningInContext);
    }

    [Fact]
    public async Task The_explanation_is_written_in_the_users_language_and_stored_with_metadata()
    {
        var (_, section) = await ImportAsync(Unique());
        await Client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = "ru" });
        try
        {
            var response = (await (await ExplainAsync(new { sentenceId = section.Sentences[0].Id, selectedText = "Hund", kind = "word" }))
                .Content.ReadFromJsonAsync<ExplanationResponse>())!;

            Assert.Contains(" in ru", response.MeaningInContext);
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().GeneratedExplanations.SingleAsync(e => e.Id == response.Id);
            Assert.Equal(("ru", "v1", "fake"), (row.ExplanationLanguage, row.PromptVersion, row.Provider));
            Assert.Equal(section.Sentences[0].Text + " " + section.Sentences[1].Text, row.ContextText);
            Assert.NotNull(row.InputTokens);
        }
        finally
        {
            await Client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = "en" });
        }
    }

    [Fact]
    public async Task The_same_text_in_another_document_is_explained_again()
    {
        var text = Unique();
        var (_, first) = await ImportAsync(text);
        var (_, second) = await ImportAsync(text, "en"); // same text, other language: another document
        var calls = Fake.Calls;

        await ExplainAsync(new { sentenceId = first.Sentences[0].Id, selectedText = "Hund", kind = "word" });
        await ExplainAsync(new { sentenceId = second.Sentences[0].Id, selectedText = "Hund", kind = "word" });

        Assert.Equal(calls + 2, Fake.Calls);
    }

    [Fact]
    public async Task Regenerate_stores_a_second_row_that_becomes_the_newest()
    {
        var (_, section) = await ImportAsync(Unique());
        var sentenceId = section.Sentences[0].Id;

        var first = (await (await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "word" })).Content.ReadFromJsonAsync<ExplanationResponse>())!;
        var regenerated = (await (await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "word", regenerate = true })).Content.ReadFromJsonAsync<ExplanationResponse>())!;
        var next = (await (await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "word" })).Content.ReadFromJsonAsync<ExplanationResponse>())!;

        Assert.False(regenerated.Cached);
        Assert.NotEqual(first.Id, regenerated.Id);
        Assert.Equal(regenerated.Id, next.Id);
        Assert.Equal(2, await StoredCountAsync(sentenceId));
    }

    [Fact]
    public async Task A_sentence_explanation_needs_the_whole_sentence_and_has_no_headword()
    {
        var (_, section) = await ImportAsync(Unique());
        var sentence = section.Sentences[0];

        await AssertProblemAsync(
            await ExplainAsync(new { sentenceId = sentence.Id, selectedText = "ging nach Hause", kind = "sentence" }),
            HttpStatusCode.BadRequest,
            ErrorCodes.SentenceTextMismatch);

        var response = (await (await ExplainAsync(new { sentenceId = sentence.Id, selectedText = sentence.Text, kind = "sentence" }))
            .Content.ReadFromJsonAsync<ExplanationResponse>())!;
        Assert.Null(response.Headword);
        Assert.Null(response.PartOfSpeech);
        Assert.Equal("sentence", response.Kind);
    }

    [Fact]
    public async Task Deleting_the_document_deletes_its_explanations()
    {
        var (documentId, section) = await ImportAsync(Unique());
        var sentenceId = section.Sentences[0].Id;
        await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "word" });
        Assert.Equal(1, await StoredCountAsync(sentenceId));

        await Client.DeleteAsync($"/api/documents/{documentId}");

        Assert.Equal(0, await StoredCountAsync(sentenceId));
    }

    [Fact]
    public async Task Invalid_requests_are_problems_with_codes()
    {
        var (_, section) = await ImportAsync(Unique());
        var sentenceId = section.Sentences[0].Id;

        await AssertProblemAsync(await ExplainAsync(new { sentenceId, selectedText = "Katze", kind = "word" }), HttpStatusCode.BadRequest, ErrorCodes.SelectionNotInSentence);
        await AssertProblemAsync(await ExplainAsync(new { sentenceId, selectedText = "hund", kind = "word" }), HttpStatusCode.BadRequest, ErrorCodes.SelectionNotInSentence);
        await AssertProblemAsync(await ExplainAsync(new { sentenceId, selectedText = " ", kind = "phrase" }), HttpStatusCode.BadRequest, ErrorCodes.InvalidSelection);
        await AssertProblemAsync(await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "letter" }), HttpStatusCode.BadRequest, ErrorCodes.InvalidKind);
        await AssertProblemAsync(await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "1" }), HttpStatusCode.BadRequest, ErrorCodes.InvalidKind);
        await AssertProblemAsync(await ExplainAsync(new { sentenceId = Guid.NewGuid(), selectedText = "Hund", kind = "word" }), HttpStatusCode.NotFound, ErrorCodes.SentenceNotFound);
        await AssertProblemAsync(await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "word" }, fixture.CreateAnonymousClient()), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task A_provider_failure_is_503_and_stores_nothing()
    {
        var (_, section) = await ImportAsync(Unique());
        var sentenceId = section.Sentences[0].Id;
        var failing = fixture.CreateClient(fixture.Factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.AddSingleton<IExplanationProvider, FailingProvider>())));

        await AssertProblemAsync(await ExplainAsync(new { sentenceId, selectedText = "Hund", kind = "word" }, failing), HttpStatusCode.ServiceUnavailable, ErrorCodes.ExplanationUnavailable);
        Assert.Equal(0, await StoredCountAsync(sentenceId));
    }

    // --- Streaming --------------------------------------------------------------------------------------------------

    private static async Task<List<(string Event, JsonElement Data)>> ReadEventsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var events = new List<(string, JsonElement)>();
        string? name = null;
        foreach (var line in (await response.Content.ReadAsStringAsync()).Split('\n'))
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                name = line["event: ".Length..].Trim();
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                events.Add((name ?? "message", JsonDocument.Parse(line["data: ".Length..]).RootElement.Clone()));
                name = null;
            }
        }

        return events;
    }

    [Fact]
    public async Task The_stream_sends_fields_in_order_then_done_and_a_cached_hit_only_done()
    {
        var (_, section) = await ImportAsync(Unique());
        var body = new { sentenceId = section.Sentences[0].Id, selectedText = "Hund", kind = "word" };

        var events = await ReadEventsAsync(await Client.PostAsJsonAsync("/api/explanations/stream", body));

        Assert.Equal(["field", "field", "field", "field", "field", "field", "done"], events.Select(e => e.Event));
        Assert.Equal(ExplanationContentParser.FieldNames, events.Take(6).Select(e => e.Data.GetProperty("name").GetString()));
        var done = events[^1].Data;
        Assert.False(done.GetProperty("cached").GetBoolean());
        Assert.Equal("Hund", done.GetProperty("headword").GetString());

        var cached = await ReadEventsAsync(await Client.PostAsJsonAsync("/api/explanations/stream", body));
        Assert.Equal(["done"], cached.Select(e => e.Event));
        Assert.True(cached[0].Data.GetProperty("cached").GetBoolean());
    }

    [Fact]
    public async Task A_sentence_stream_does_not_send_headword_or_part_of_speech()
    {
        var (_, section) = await ImportAsync(Unique());
        var sentence = section.Sentences[0];

        var events = await ReadEventsAsync(await Client.PostAsJsonAsync("/api/explanations/stream", new { sentenceId = sentence.Id, selectedText = sentence.Text, kind = "sentence" }));

        Assert.DoesNotContain(events, e => e.Event == "field" && e.Data.GetProperty("name").GetString() is "headword" or "partOfSpeech");
    }

    [Fact]
    public async Task A_stream_validation_error_is_a_problem_before_streaming()
    {
        var (_, section) = await ImportAsync(Unique());

        var response = await Client.PostAsJsonAsync("/api/explanations/stream", new { sentenceId = section.Sentences[0].Id, selectedText = "Katze", kind = "word" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.SelectionNotInSentence);
    }

    [Fact]
    public async Task A_failing_provider_ends_the_stream_with_reset_and_error_and_stores_nothing()
    {
        var (_, section) = await ImportAsync(Unique());
        var sentenceId = section.Sentences[0].Id;
        var failing = fixture.CreateClient(fixture.Factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.AddSingleton<IExplanationProvider, FailingProvider>())));

        var events = await ReadEventsAsync(await failing.PostAsJsonAsync("/api/explanations/stream", new { sentenceId, selectedText = "Hund", kind = "word" }));

        Assert.Equal(["field", "reset", "error"], events.Select(e => e.Event));
        Assert.Equal(ErrorCodes.ExplanationUnavailable, events[^1].Data.GetProperty("code").GetString());
        Assert.Equal(0, await StoredCountAsync(sentenceId));
    }

    [Fact]
    public async Task Me_reports_explanations_as_available_in_testing()
    {
        var me = await Client.GetFromJsonAsync<MeResponse>("/api/me");

        Assert.True(me!.Features.Explanations);
        Assert.True(me.Features.Speech); // available with the fake since Slice 11
    }

    /// <summary>Streams a partial field, announces a second attempt, then gives up, like the real adapter would.</summary>
    private sealed class FailingProvider : IExplanationProvider
    {
        public async IAsyncEnumerable<ExplanationStreamItem> StreamAsync(ExplanationRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return new ExplanationStreamItem.Chunk("""{"headword":"x",""");
            yield return new ExplanationStreamItem.Reset();
            throw new ExplanationProviderException("down");
        }
    }
}
