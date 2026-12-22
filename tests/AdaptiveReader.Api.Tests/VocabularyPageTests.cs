using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S11: list, detail, edits, and deletions of vocabulary items and encounters.</summary>
[Collection(ApiCollection.Name)]
public sealed class VocabularyPageTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _users = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Users.Where(u => _users.Contains(u.Id)).ExecuteDeleteAsync(); // cascades to documents and vocabulary
    }

    /// <summary>A fresh user, so lists and counts contain only what the test creates.</summary>
    private async Task<HttpClient> NewUserAsync()
    {
        var id = Guid.CreateVersion7();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = id, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        _users.Add(id);
        return fixture.CreateClient(fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddScoped<ICurrentUser>(_ => new FixedUser(id)))));
    }

    private static async Task<SectionResponse> ImportAsync(HttpClient client, string language, string text)
    {
        var created = await client.PostAsJsonAsync("/api/documents", new { language, text });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!.Id;
        var document = (await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{id}"))!;
        return (await client.GetFromJsonAsync<SectionResponse>($"/api/documents/{id}/sections/{document.Sections[0].Id}"))!;
    }

    private static async Task<SaveVocabularyResponse> SaveAsync(HttpClient client, string language, string headword, string surface, Guid sentenceId, string? note = null)
    {
        var response = await client.PostAsJsonAsync("/api/vocabulary", new { language, headword, surfaceForm = surface, sentenceId, note });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SaveVocabularyResponse>())!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    /// <summary>German document with three sentences and an English one; saves Haus (2 encounters), gehen, and house.</summary>
    private static async Task<(SaveVocabularyResponse Haus, SaveVocabularyResponse Gehen, SaveVocabularyResponse House, SectionResponse De)> SeedAsync(HttpClient client)
    {
        var de = await ImportAsync(client, "de", "Das Haus ist alt. Er ging ins Haus. Wir gehen spazieren.");
        var en = await ImportAsync(client, "en", "The house is small.");
        var haus = await SaveAsync(client, "de", "Haus", "Haus", de.Sentences[0].Id, "first note");
        await SaveAsync(client, "de", "Haus", "Haus", de.Sentences[1].Id, "latest note");
        var gehen = await SaveAsync(client, "de", "gehen", "ging", de.Sentences[1].Id);
        var house = await SaveAsync(client, "en", "house", "house", en.Sentences[0].Id);
        return (haus, gehen, house, de);
    }

    [Fact]
    public async Task The_list_is_newest_first_with_counts_and_the_latest_encounter()
    {
        var client = await NewUserAsync();
        await SeedAsync(client);

        var page = (await client.GetFromJsonAsync<VocabularyPageResponse>("/api/vocabulary"))!;

        Assert.Equal((3, 1, VocabularyEndpoints.DefaultPageSize), (page.Total, page.Page, page.PageSize));
        Assert.Equal(["house", "gehen", "Haus"], page.Items.Select(i => i.Headword));
        var haus = page.Items[2];
        Assert.Equal((2, "Learning", "de", "latest note", "Er ging ins Haus."), (haus.EncounterCount, haus.Status, haus.Language, haus.LatestNote, haus.LatestSentenceText));
    }

    [Theory]
    [InlineData("?language=de", new[] { "gehen", "Haus" })]
    [InlineData("?language=en", new[] { "house" })]
    [InlineData("?search=%20HAU%20", new[] { "Haus" })]
    [InlineData("?search=OUS", new[] { "house" })]
    [InlineData("?search=geh", new[] { "gehen" })]
    [InlineData("?search=zzz", new string[0])]
    [InlineData("?language=de&search=haus", new[] { "Haus" })]
    public async Task Filters_and_search_on_the_normalised_headword(string query, string[] expected)
    {
        var client = await NewUserAsync();
        await SeedAsync(client);

        var page = (await client.GetFromJsonAsync<VocabularyPageResponse>("/api/vocabulary" + query))!;

        Assert.Equal(expected, page.Items.Select(i => i.Headword));
        Assert.Equal(expected.Length, page.Total);
    }

    [Fact]
    public async Task Status_filter_and_paging()
    {
        var client = await NewUserAsync();
        var (haus, _, _, _) = await SeedAsync(client);
        await client.PatchAsJsonAsync($"/api/vocabulary/{haus.Item.Id}", new { status = "Known" });

        var known = (await client.GetFromJsonAsync<VocabularyPageResponse>("/api/vocabulary?status=known"))!;
        var second = (await client.GetFromJsonAsync<VocabularyPageResponse>("/api/vocabulary?page=2&pageSize=2"))!;
        var beyond = (await client.GetFromJsonAsync<VocabularyPageResponse>("/api/vocabulary?page=5&pageSize=2"))!;

        Assert.Equal(["Haus"], known.Items.Select(i => i.Headword));
        Assert.Equal(["Haus"], second.Items.Select(i => i.Headword));
        Assert.Equal(3, second.Total);
        Assert.Empty(beyond.Items);
    }

    [Theory]
    [InlineData("?page=0", "invalid_paging")]
    [InlineData("?pageSize=0", "invalid_paging")]
    [InlineData("?pageSize=201", "invalid_paging")]
    [InlineData("?language=fr", "invalid_language")]
    [InlineData("?status=Forgotten", "invalid_status")]
    [InlineData("?status=1", "invalid_status")]
    public async Task Invalid_list_parameters_are_400(string query, string code) =>
        await AssertProblemAsync(await (await NewUserAsync()).GetAsync("/api/vocabulary" + query), HttpStatusCode.BadRequest, code);

    [Fact]
    public async Task Page_size_200_is_allowed() =>
        Assert.Equal(HttpStatusCode.OK, (await (await NewUserAsync()).GetAsync("/api/vocabulary?pageSize=200")).StatusCode);

    [Fact]
    public async Task The_item_shows_every_encounter_newest_first_with_its_reader_link()
    {
        var client = await NewUserAsync();
        var (haus, _, _, de) = await SeedAsync(client);

        var item = (await client.GetFromJsonAsync<VocabularyItemResponse>($"/api/vocabulary/{haus.Item.Id}"))!;

        Assert.Equal(("Haus", "de", "Learning"), (item.Headword, item.Language, item.Status));
        Assert.Equal(["Er ging ins Haus.", "Das Haus ist alt."], item.Encounters.Select(e => e.SentenceText));
        var latest = item.Encounters[0];
        Assert.Equal((de.Sentences[1].Id, de.DocumentId, de.Id, "latest note"), (latest.SentenceId!.Value, latest.DocumentId!.Value, latest.SectionId!.Value, latest.Note));
    }

    [Fact]
    public async Task Items_of_another_user_and_unknown_ids_are_404()
    {
        var owner = await NewUserAsync();
        var (haus, _, _, _) = await SeedAsync(owner);
        var other = await NewUserAsync();
        var encounterId = haus.EncounterId;

        await AssertProblemAsync(await other.GetAsync($"/api/vocabulary/{haus.Item.Id}"), HttpStatusCode.NotFound, ErrorCodes.VocabularyItemNotFound);
        await AssertProblemAsync(await other.PatchAsJsonAsync($"/api/vocabulary/{haus.Item.Id}", new { status = "Known" }), HttpStatusCode.NotFound, ErrorCodes.VocabularyItemNotFound);
        await AssertProblemAsync(await other.DeleteAsync($"/api/vocabulary/{haus.Item.Id}"), HttpStatusCode.NotFound, ErrorCodes.VocabularyItemNotFound);
        await AssertProblemAsync(await other.PatchAsJsonAsync($"/api/vocabulary/{haus.Item.Id}/encounters/{encounterId}", new { note = "x" }), HttpStatusCode.NotFound, ErrorCodes.EncounterNotFound);
        await AssertProblemAsync(await other.DeleteAsync($"/api/vocabulary/{haus.Item.Id}/encounters/{encounterId}"), HttpStatusCode.NotFound, ErrorCodes.EncounterNotFound);
        await AssertProblemAsync(await owner.GetAsync($"/api/vocabulary/{Guid.NewGuid()}"), HttpStatusCode.NotFound, ErrorCodes.VocabularyItemNotFound);
        Assert.Equal(2, (await owner.GetFromJsonAsync<VocabularyItemResponse>($"/api/vocabulary/{haus.Item.Id}"))!.Encounters.Count);
    }

    [Fact]
    public async Task Status_and_headword_can_be_changed()
    {
        var client = await NewUserAsync();
        var (_, gehen, _, _) = await SeedAsync(client);

        var updated = (await (await client.PatchAsJsonAsync($"/api/vocabulary/{gehen.Item.Id}", new { status = "known", headword = "  hingehen " }))
            .Content.ReadFromJsonAsync<VocabularyItemResponse>())!;
        var recased = (await (await client.PatchAsJsonAsync($"/api/vocabulary/{gehen.Item.Id}", new { headword = "Hingehen" }))
            .Content.ReadFromJsonAsync<VocabularyItemResponse>())!;

        Assert.Equal(("hingehen", "Known"), (updated.Headword, updated.Status));
        Assert.Equal("Hingehen", recased.Headword);
        Assert.True(recased.UpdatedAt >= updated.UpdatedAt);
    }

    [Fact]
    public async Task A_headword_that_another_item_has_is_409_with_that_item()
    {
        var client = await NewUserAsync();
        var (haus, gehen, house, _) = await SeedAsync(client);

        var response = await client.PatchAsJsonAsync($"/api/vocabulary/{gehen.Item.Id}", new { headword = "HAUS" });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, ErrorCodes.HeadwordTaken);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(haus.Item.Id, json.RootElement.GetProperty("vocabularyItemId").GetGuid());
        // Another language is another vocabulary: the English "house" may become "Haus".
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/vocabulary/{house.Item.Id}", new { headword = "Haus" })).StatusCode);
    }

    [Theory]
    [InlineData("""{"headword":"123"}""", "invalid_headword")]
    [InlineData("""{"headword":""}""", "invalid_headword")]
    [InlineData("""{"status":"Forgotten"}""", "invalid_status")]
    public async Task Invalid_changes_are_400(string body, string code)
    {
        var client = await NewUserAsync();
        var (haus, _, _, _) = await SeedAsync(client);

        var response = await client.PatchAsync($"/api/vocabulary/{haus.Item.Id}", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, code);
    }

    [Fact]
    public async Task An_encounter_note_can_be_changed_and_cleared()
    {
        var client = await NewUserAsync();
        var (haus, _, _, _) = await SeedAsync(client);
        var url = $"/api/vocabulary/{haus.Item.Id}/encounters/{haus.EncounterId}";

        var changed = (await (await client.PatchAsJsonAsync(url, new { note = " house, building " })).Content.ReadFromJsonAsync<EncounterResponse>())!;
        var cleared = (await (await client.PatchAsJsonAsync(url, new { note = "" })).Content.ReadFromJsonAsync<EncounterResponse>())!;

        Assert.Equal("house, building", changed.Note);
        Assert.Null(cleared.Note);
        await AssertProblemAsync(await client.PatchAsJsonAsync(url, new { note = new string('n', 1001) }), HttpStatusCode.BadRequest, ErrorCodes.NoteTooLong);
    }

    [Fact]
    public async Task An_encounter_of_another_item_cannot_be_reached_through_this_item()
    {
        var client = await NewUserAsync();
        var (haus, gehen, _, _) = await SeedAsync(client);

        await AssertProblemAsync(await client.DeleteAsync($"/api/vocabulary/{gehen.Item.Id}/encounters/{haus.EncounterId}"), HttpStatusCode.NotFound, ErrorCodes.EncounterNotFound);
    }

    [Fact]
    public async Task Deleting_the_last_encounter_keeps_the_item_and_removes_the_mark()
    {
        var client = await NewUserAsync();
        var (_, gehen, _, de) = await SeedAsync(client);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/vocabulary/{gehen.Item.Id}/encounters/{gehen.EncounterId}")).StatusCode);

        var item = (await client.GetFromJsonAsync<VocabularyItemResponse>($"/api/vocabulary/{gehen.Item.Id}"))!;
        Assert.Empty(item.Encounters);
        var section = (await client.GetFromJsonAsync<SectionResponse>($"/api/documents/{de.DocumentId}/sections/{de.Id}"))!;
        Assert.DoesNotContain(section.Encounters, e => e.SurfaceForm == "ging");
    }

    [Fact]
    public async Task Deleting_an_item_removes_its_encounters()
    {
        var client = await NewUserAsync();
        var (haus, _, _, de) = await SeedAsync(client);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/vocabulary/{haus.Item.Id}")).StatusCode);

        await AssertProblemAsync(await client.GetAsync($"/api/vocabulary/{haus.Item.Id}"), HttpStatusCode.NotFound, ErrorCodes.VocabularyItemNotFound);
        var section = (await client.GetFromJsonAsync<SectionResponse>($"/api/documents/{de.DocumentId}/sections/{de.Id}"))!;
        Assert.DoesNotContain(section.Encounters, e => e.SurfaceForm == "Haus");
        Assert.Equal(2, (await client.GetFromJsonAsync<VocabularyPageResponse>("/api/vocabulary"))!.Total);
    }

    private sealed class FixedUser(Guid id) : ICurrentUser
    {
        public Guid Id => id;
    }
}
