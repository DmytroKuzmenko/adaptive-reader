using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S10 and the section encounters of S4/S11.</summary>
[Collection(ApiCollection.Name)]
public sealed class VocabularyEndpointsTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _documents = [];

    private HttpClient Client => fixture.CreateClient();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Items are per user and language; each test uses unique headwords, so removing them by marker is safe.
        await db.VocabularyItems.Where(i => i.Headword.Contains("zq")).ExecuteDeleteAsync();
        await db.Documents.Where(d => _documents.Contains(d.Id)).ExecuteDeleteAsync();
    }

    /// <summary>A unique word ("zq" + random letters) so tests never share vocabulary items.</summary>
    private static string Word() => "zq" + new string(Guid.NewGuid().ToString("N").Where(char.IsLetter).Take(8).ToArray());

    private async Task<(DocumentResponse Document, SectionResponse Section)> ImportAsync(string language, string text)
    {
        var created = await Client.PostAsJsonAsync("/api/documents", new { language, text });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!.Id;
        _documents.Add(id);
        var document = (await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{id}"))!;
        var section = (await Client.GetFromJsonAsync<SectionResponse>($"/api/documents/{id}/sections/{document.Sections[0].Id}"))!;
        return (document, section);
    }

    private Task<HttpResponseMessage> SaveAsync(object body) => Client.PostAsJsonAsync("/api/vocabulary", body);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Save_creates_an_item_and_an_encounter_that_the_section_reports()
    {
        var word = Word();
        var (document, section) = await ImportAsync("de", $"Der {word} ging nach Hause. Es regnete.");
        var sentence = section.Sentences[0];

        var response = await SaveAsync(new { language = "de", headword = $"  {word}  ", surfaceForm = word, sentenceId = sentence.Id, note = " walked " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<SaveVocabularyResponse>())!;
        Assert.True(saved.Created);
        Assert.Equal(word, saved.Item.Headword);
        Assert.Equal("Learning", saved.Item.Status);
        Assert.Equal(1, saved.Item.EncounterCount);

        var reloaded = (await Client.GetFromJsonAsync<SectionResponse>($"/api/documents/{document.Id}/sections/{section.Id}"))!;
        var mark = Assert.Single(reloaded.Encounters);
        Assert.Equal(new EncounterMarkResponse(sentence.Id, word, saved.Item.Id), mark);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var encounter = await scope.ServiceProvider.GetRequiredService<AppDbContext>().WordEncounters.SingleAsync(e => e.Id == saved.EncounterId);
        Assert.Equal("walked", encounter.Note);
        Assert.Equal(sentence.Text, encounter.SentenceText);
        Assert.Equal(document.Title, encounter.DocumentTitle);
    }

    [Fact]
    public async Task The_same_headword_from_another_sentence_reuses_the_item_regardless_of_case()
    {
        var word = Word();
        var (_, section) = await ImportAsync("de", $"Ein {word} kam. Dann kam noch ein {word}.");

        var first = await (await SaveAsync(new { language = "de", headword = word, surfaceForm = word, sentenceId = section.Sentences[0].Id }))
            .Content.ReadFromJsonAsync<SaveVocabularyResponse>();
        var second = await SaveAsync(new { language = "de", headword = word.ToUpperInvariant(), surfaceForm = word, sentenceId = section.Sentences[1].Id });

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var body = (await second.Content.ReadFromJsonAsync<SaveVocabularyResponse>())!;
        Assert.False(body.Created);
        Assert.Equal(first!.Item.Id, body.Item.Id);
        Assert.Equal(word, body.Item.Headword); // the original casing stays
        Assert.Equal(2, body.Item.EncounterCount);
    }

    [Fact]
    public async Task Saving_the_same_sentence_twice_updates_the_note_instead_of_duplicating()
    {
        var word = Word();
        var (_, section) = await ImportAsync("en", $"The {word} sat quietly.");
        var sentenceId = section.Sentences[0].Id;

        var first = (await (await SaveAsync(new { language = "en", headword = word, surfaceForm = word, sentenceId, note = "first" }))
            .Content.ReadFromJsonAsync<SaveVocabularyResponse>())!;
        var second = (await (await SaveAsync(new { language = "en", headword = word, surfaceForm = word, sentenceId, note = "second" }))
            .Content.ReadFromJsonAsync<SaveVocabularyResponse>())!;
        var third = (await (await SaveAsync(new { language = "en", headword = word, surfaceForm = word, sentenceId }))
            .Content.ReadFromJsonAsync<SaveVocabularyResponse>())!;

        Assert.Equal(first.EncounterId, second.EncounterId);
        Assert.Equal(1, third.Item.EncounterCount);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var encounter = await scope.ServiceProvider.GetRequiredService<AppDbContext>().WordEncounters.SingleAsync(e => e.Id == first.EncounterId);
        Assert.Equal("second", encounter.Note); // a save without a note keeps the existing one
    }

    [Fact]
    public async Task A_phrase_is_an_item_with_spaces()
    {
        var word = Word();
        var (_, section) = await ImportAsync("de", $"Er musste zur {word} gehen.");

        var response = await SaveAsync(new { language = "de", headword = $"zur {word} gehen", surfaceForm = $"zur {word} gehen", sentenceId = section.Sentences[0].Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Validation_errors_are_400_with_specific_codes()
    {
        var word = Word();
        var (_, section) = await ImportAsync("de", $"Das {word} ist alt.");
        var sentenceId = section.Sentences[0].Id;

        await AssertProblemAsync(await SaveAsync(new { language = "de", headword = word, surfaceForm = "Haus", sentenceId }), HttpStatusCode.BadRequest, ErrorCodes.SurfaceFormNotInSentence);
        await AssertProblemAsync(await SaveAsync(new { language = "de", headword = word, surfaceForm = word.ToUpperInvariant(), sentenceId }), HttpStatusCode.BadRequest, ErrorCodes.SurfaceFormNotInSentence);
        await AssertProblemAsync(await SaveAsync(new { language = "en", headword = word, surfaceForm = word, sentenceId }), HttpStatusCode.BadRequest, ErrorCodes.LanguageMismatch);
        await AssertProblemAsync(await SaveAsync(new { language = "fr", headword = word, surfaceForm = word, sentenceId }), HttpStatusCode.BadRequest, ErrorCodes.InvalidLanguage);
        await AssertProblemAsync(await SaveAsync(new { language = "de", headword = "123", surfaceForm = word, sentenceId }), HttpStatusCode.BadRequest, ErrorCodes.InvalidHeadword);
        await AssertProblemAsync(await SaveAsync(new { language = "de", headword = new string('a', 101), surfaceForm = word, sentenceId }), HttpStatusCode.BadRequest, ErrorCodes.InvalidHeadword);
        await AssertProblemAsync(await SaveAsync(new { language = "de", headword = word, surfaceForm = " ", sentenceId }), HttpStatusCode.BadRequest, ErrorCodes.InvalidSurfaceForm);
        await AssertProblemAsync(await SaveAsync(new { language = "de", headword = word, surfaceForm = word, sentenceId, note = new string('n', 1001) }), HttpStatusCode.BadRequest, ErrorCodes.NoteTooLong);
        await AssertProblemAsync(await SaveAsync(new { language = "de", headword = word, surfaceForm = word, sentenceId = Guid.NewGuid() }), HttpStatusCode.NotFound, ErrorCodes.SentenceNotFound);
    }

    [Fact]
    public async Task A_sentence_of_another_user_is_404()
    {
        var word = Word();
        var (_, section) = await ImportAsync("de", $"Ein {word} lief.");
        var otherUser = Guid.CreateVersion7();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = otherUser, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        try
        {
            var factory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddScoped<ICurrentUser>(_ => new FixedUser(otherUser))));
            var response = await fixture.CreateClient(factory).PostAsJsonAsync(
                "/api/vocabulary",
                new { language = "de", headword = word, surfaceForm = word, sentenceId = section.Sentences[0].Id });

            await AssertProblemAsync(response, HttpStatusCode.NotFound, ErrorCodes.SentenceNotFound);
        }
        finally
        {
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == otherUser).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Deleting_the_document_keeps_the_encounter_snapshot_and_clears_the_references()
    {
        var word = Word();
        var (document, section) = await ImportAsync("en", $"A {word} appeared.");
        var saved = (await (await SaveAsync(new { language = "en", headword = word, surfaceForm = word, sentenceId = section.Sentences[0].Id }))
            .Content.ReadFromJsonAsync<SaveVocabularyResponse>())!;

        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/documents/{document.Id}")).StatusCode);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var encounter = await scope.ServiceProvider.GetRequiredService<AppDbContext>().WordEncounters.SingleAsync(e => e.Id == saved.EncounterId);
        Assert.Null(encounter.SentenceId);
        Assert.Null(encounter.SectionId);
        Assert.Null(encounter.DocumentId);
        Assert.Equal($"A {word} appeared.", encounter.SentenceText);
        Assert.Equal(document.Title, encounter.DocumentTitle);
    }

    [Fact]
    public async Task Concurrent_saves_of_a_new_headword_create_one_item()
    {
        var word = Word();
        var (_, section) = await ImportAsync("de", $"Der {word} schlief.");
        var body = new { language = "de", headword = word, surfaceForm = word, sentenceId = section.Sentences[0].Id };

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SaveAsync(body)));

        Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode, r.StatusCode.ToString()));
        var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<SaveVocabularyResponse>())!.Item.Id));
        Assert.Single(ids.Distinct());
    }

    private sealed class FixedUser(Guid id) : ICurrentUser
    {
        public Guid Id => id;
    }
}
