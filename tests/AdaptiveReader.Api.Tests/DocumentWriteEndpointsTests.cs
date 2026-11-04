using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// POST, PATCH and DELETE on /api/documents. Every test acts as its own freshly created user (X-Test-User header)
/// so that it never touches the seeded user's documents that the read-only tests rely on.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DocumentWriteEndpointsTests(ApiFixture fixture)
{
    private const string GermanText =
        "# Die Brücke\r\n\r\nDr. Lehmann kam am 3. Mai an. Er blieb.\r\n\r\nKapitel 2\r\n\r\nEs regnete. „Komm!“, sagte sie.";

    private async Task<(HttpClient Client, Guid UserId)> NewUserAsync()
    {
        var userId = Guid.CreateVersion7();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = userId, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        return (ClientFor(userId), userId);
    }

    private HttpClient ClientFor(Guid userId)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add(HeaderCurrentUser.HeaderName, userId.ToString());
        return client;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string? language, string? text, string? title = null) =>
        client.PostAsJsonAsync("/api/documents", new { language, title, text });

    private static async Task<CreateDocumentResponse> CreateAsync(HttpClient client, string language, string text, string? title = null)
    {
        var response = await PostAsync(client, language, text, title);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CreateDocumentResponse>();
        return Assert.IsType<CreateDocumentResponse>(body);
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal((int)status, json.GetProperty("status").GetInt32());
        Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    private static async Task AssertValidationErrorAsync(HttpResponseMessage response, string field)
    {
        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out var messages), $"No error for '{field}'.");
        Assert.NotEmpty(messages.EnumerateArray());
    }

    private static async Task<List<DocumentSummaryResponse>> ListAsync(HttpClient client) =>
        Assert.IsType<List<DocumentSummaryResponse>>(await client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"));

    // POST

    [Fact]
    public async Task Post_imports_the_text_and_the_document_can_be_read_back()
    {
        var (client, _) = await NewUserAsync();

        var response = await PostAsync(client, "de", GermanText);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreateDocumentResponse>();
        Assert.NotNull(created);
        Assert.Equal("Die Brücke", created.Title);
        Assert.Equal("de", created.Language);
        Assert.Equal(2, created.SectionCount);
        Assert.Equal(18, created.WordCount);
        Assert.Equal($"/api/documents/{created.Id}", response.Headers.Location?.OriginalString);

        var list = await ListAsync(client);
        var listed = Assert.Single(list);
        Assert.Equal(created.Id, listed.Id);
        Assert.Equal(2, listed.SectionCount);

        var detail = await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        Assert.Equal(new[] { "Die Brücke", "Kapitel 2" }, detail!.Sections.Select(s => s.Title));
        var section = await client.GetFromJsonAsync<SectionResponse>($"/api/documents/{created.Id}/sections/{detail.Sections[0].Id}");
        Assert.Equal(new[] { "Dr. Lehmann kam am 3. Mai an.", "Er blieb." }, section!.Sentences.Select(s => s.Text));
        Assert.Equal(new[] { 0, 1 }, section.Sentences.Select(s => s.Order));
    }

    [Fact]
    public async Task Post_uses_the_trimmed_provided_title()
    {
        var (client, _) = await NewUserAsync();

        var created = await CreateAsync(client, "en", "Some text. More text.", "  My title  ");

        Assert.Equal("My title", created.Title);
        Assert.Equal("My title", Assert.Single(await ListAsync(client)).Title);
    }

    [Fact]
    public async Task Post_accepts_the_longest_allowed_title()
    {
        var (client, _) = await NewUserAsync();

        var created = await CreateAsync(client, "en", "Some text.", new string('t', 200));

        Assert.Equal(200, created.Title.Length);
    }

    [Theory]
    [InlineData("fr", "Text.", 0, "language")]
    [InlineData("DE", "Text.", 0, "language")]
    [InlineData(null, "Text.", 0, "language")]
    [InlineData("de", "", 0, "text")]
    [InlineData("de", "   \r\n\t ", 0, "text")]
    [InlineData("de", null, 0, "text")]
    [InlineData("de", "# Only\n\nKapitel 2\n\n## headings", 0, "text")]
    [InlineData("de", "Text.", 201, "title")]
    public async Task Post_rejects_invalid_input_with_a_validation_error(string? language, string? text, int titleLength, string field)
    {
        var (client, userId) = await NewUserAsync();

        var response = await PostAsync(client, language, text, titleLength > 0 ? new string('t', titleLength) : null);

        await AssertValidationErrorAsync(response, field);
        Assert.Empty(await ListAsync(client));
    }

    [Fact]
    public async Task Post_rejects_text_longer_than_one_million_characters()
    {
        var (client, _) = await NewUserAsync();

        var response = await PostAsync(client, "en", new string('a', 1_000_001));

        await AssertValidationErrorAsync(response, "text");
        Assert.Empty(await ListAsync(client));
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("")]
    [InlineData("null")]
    public async Task Post_rejects_malformed_bodies_with_a_validation_code(string body)
    {
        var (client, _) = await NewUserAsync();

        var response = await client.PostAsync("/api/documents", new StringContent(body, Encoding.UTF8, "application/json"));

        await ReadProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task Post_of_the_same_text_is_a_conflict_that_returns_the_existing_document_id()
    {
        var (client, _) = await NewUserAsync();
        var first = await CreateAsync(client, "de", GermanText, "First title");

        // Different title and line endings; the normalised text and language are identical.
        var response = await PostAsync(client, "de", GermanText.Replace("\r\n", "\n"), "Another title");

        var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict, ErrorCodes.DocumentDuplicate);
        Assert.Equal(first.Id, problem.GetProperty("existingDocumentId").GetGuid());
        Assert.Equal("First title", Assert.Single(await ListAsync(client)).Title);
    }

    [Fact]
    public async Task Duplicate_detection_still_applies_after_the_document_was_renamed()
    {
        var (client, _) = await NewUserAsync();
        var first = await CreateAsync(client, "en", "Same text here.");
        (await client.PatchAsJsonAsync($"/api/documents/{first.Id}", new { title = "Renamed" })).EnsureSuccessStatusCode();

        var response = await PostAsync(client, "en", "Same text here.");

        var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict, ErrorCodes.DocumentDuplicate);
        Assert.Equal(first.Id, problem.GetProperty("existingDocumentId").GetGuid());
    }

    [Fact]
    public async Task The_same_text_in_the_other_language_is_a_separate_document()
    {
        var (client, _) = await NewUserAsync();
        var german = await CreateAsync(client, "de", "Gut.");

        var english = await CreateAsync(client, "en", "Gut.");

        Assert.NotEqual(german.Id, english.Id);
        Assert.Equal(2, (await ListAsync(client)).Count);
    }

    [Fact]
    public async Task The_same_text_is_allowed_for_another_user_and_is_not_reported_as_a_duplicate()
    {
        var (first, _) = await NewUserAsync();
        var (second, _) = await NewUserAsync();
        var firstDocument = await CreateAsync(first, "en", "Shared words.");

        var secondDocument = await CreateAsync(second, "en", "Shared words.");

        Assert.NotEqual(firstDocument.Id, secondDocument.Id);
    }

    [Fact]
    public async Task Concurrent_imports_of_the_same_text_create_one_document_and_conflict_for_the_rest()
    {
        var (_, userId) = await NewUserAsync();
        const string text = "Race condition text. It is imported many times at once.";

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostAsync(ClientFor(userId), "en", text)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var documents = await ListAsync(ClientFor(userId));
        var winner = Assert.Single(documents);
        foreach (var conflict in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
        {
            var problem = await ReadProblemAsync(conflict, HttpStatusCode.Conflict, ErrorCodes.DocumentDuplicate);
            Assert.Equal(winner.Id, problem.GetProperty("existingDocumentId").GetGuid());
        }
    }

    // PATCH

    [Fact]
    public async Task Patch_renames_the_document_and_returns_the_updated_summary()
    {
        var (client, _) = await NewUserAsync();
        var created = await CreateAsync(client, "de", GermanText);

        var response = await client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = "  Neuer Titel  " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var summary = await response.Content.ReadFromJsonAsync<DocumentSummaryResponse>();
        Assert.NotNull(summary);
        Assert.Equal(created.Id, summary.Id);
        Assert.Equal("Neuer Titel", summary.Title);
        Assert.Equal("de", summary.Language);
        Assert.Equal(created.WordCount, summary.WordCount);
        Assert.Equal(2, summary.SectionCount);
        Assert.Equal("Neuer Titel", Assert.Single(await ListAsync(client)).Title);
        var detail = await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        Assert.Equal("Neuer Titel", detail!.Title);
        // Renaming never touches the sections.
        Assert.Equal(new[] { "Die Brücke", "Kapitel 2" }, detail.Sections.Select(s => s.Title));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Patch_rejects_a_missing_or_blank_title(string? title)
    {
        var (client, _) = await NewUserAsync();
        var created = await CreateAsync(client, "en", "Some text.", "Keep me");

        var response = await client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title });

        await AssertValidationErrorAsync(response, "title");
        Assert.Equal("Keep me", Assert.Single(await ListAsync(client)).Title);
    }

    [Fact]
    public async Task Patch_rejects_a_title_over_200_characters_and_accepts_exactly_200()
    {
        var (client, _) = await NewUserAsync();
        var created = await CreateAsync(client, "en", "Some text.", "Keep me");

        var tooLong = await client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = new string('t', 201) });
        await AssertValidationErrorAsync(tooLong, "title");

        var exact = await client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = new string('t', 200) });
        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
    }

    [Fact]
    public async Task Patch_of_an_unknown_document_is_not_found()
    {
        var (client, _) = await NewUserAsync();

        var response = await client.PatchAsJsonAsync($"/api/documents/{Guid.NewGuid()}", new { title = "Whatever" });

        await ReadProblemAsync(response, HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
    }

    [Fact]
    public async Task Patch_of_another_users_document_is_not_found_and_changes_nothing()
    {
        var (owner, _) = await NewUserAsync();
        var (intruder, _) = await NewUserAsync();
        var created = await CreateAsync(owner, "en", "Private text.", "Original");

        var response = await intruder.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = "Hijacked" });

        await ReadProblemAsync(response, HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
        Assert.Equal("Original", Assert.Single(await ListAsync(owner)).Title);
    }

    // DELETE

    [Fact]
    public async Task Delete_removes_the_document_with_its_sections_and_sentences()
    {
        var (client, _) = await NewUserAsync();
        var created = await CreateAsync(client, "de", GermanText);
        var detail = await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        var sectionIds = detail!.Sections.Select(s => s.Id).ToList();

        var response = await client.DeleteAsync($"/api/documents/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await ListAsync(client));
        await ReadProblemAsync(await client.GetAsync($"/api/documents/{created.Id}"), HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
        await ReadProblemAsync(
            await client.GetAsync($"/api/documents/{created.Id}/sections/{sectionIds[0]}"),
            HttpStatusCode.NotFound,
            ErrorCodes.DocumentNotFound);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Documents.AnyAsync(d => d.Id == created.Id));
        Assert.False(await db.Sections.AnyAsync(s => sectionIds.Contains(s.Id)));
        Assert.False(await db.Sentences.AnyAsync(s => sectionIds.Contains(s.SectionId)));
    }

    [Fact]
    public async Task Deleted_text_can_be_imported_again()
    {
        var (client, _) = await NewUserAsync();
        var first = await CreateAsync(client, "en", "Come back later.");
        (await client.DeleteAsync($"/api/documents/{first.Id}")).EnsureSuccessStatusCode();

        var again = await CreateAsync(client, "en", "Come back later.");

        Assert.NotEqual(first.Id, again.Id);
    }

    [Fact]
    public async Task Deleting_twice_or_deleting_an_unknown_document_is_not_found()
    {
        var (client, _) = await NewUserAsync();
        var created = await CreateAsync(client, "en", "Short lived.");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/documents/{created.Id}")).StatusCode);
        await ReadProblemAsync(await client.DeleteAsync($"/api/documents/{created.Id}"), HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
        await ReadProblemAsync(await client.DeleteAsync($"/api/documents/{Guid.NewGuid()}"), HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
    }

    [Fact]
    public async Task Delete_of_another_users_document_is_not_found_and_keeps_the_document()
    {
        var (owner, _) = await NewUserAsync();
        var (intruder, _) = await NewUserAsync();
        var created = await CreateAsync(owner, "en", "Not yours to delete.");

        var response = await intruder.DeleteAsync($"/api/documents/{created.Id}");

        await ReadProblemAsync(response, HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
        Assert.Single(await ListAsync(owner));
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/documents/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task Users_only_see_their_own_imports()
    {
        var (first, _) = await NewUserAsync();
        var (second, _) = await NewUserAsync();
        var created = await CreateAsync(first, "en", "Only for the first user.");

        Assert.Empty(await ListAsync(second));
        await ReadProblemAsync(await second.GetAsync($"/api/documents/{created.Id}"), HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
    }
}
