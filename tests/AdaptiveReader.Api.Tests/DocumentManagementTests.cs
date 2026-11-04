using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>Import, rename and delete (Slice 3). Documents created here are removed again so other tests see only the seed.</summary>
[Collection(ApiCollection.Name)]
public sealed class DocumentManagementTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _created = [];
    private readonly List<Guid> _createdUsers = [];

    private HttpClient Client => fixture.Factory.CreateClient();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Documents.Where(d => _created.Contains(d.Id)).ExecuteDeleteAsync();
        await db.Users.Where(u => _createdUsers.Contains(u.Id)).ExecuteDeleteAsync();
    }

    private static string UniqueText(string marker = "") =>
        $"# Test {Guid.NewGuid():N}\n\nFirst sentence here. Second sentence follows. {marker}\n\n# Part two\n\nAnother paragraph is here.";

    private async Task<CreatedDocumentResponse> ImportAsync(string language, string text, string? title = null)
    {
        var response = await Client.PostAsJsonAsync("/api/documents", new { language, title, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedDocumentResponse>();
        Assert.NotNull(created);
        _created.Add(created.Id);
        return created;
    }

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("code").GetString();
    }

    /// <summary>A client that acts as a different user.</summary>
    private async Task<HttpClient> ClientForNewUserAsync()
    {
        var userId = Guid.CreateVersion7();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = userId, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        _createdUsers.Add(userId);
        var factory = fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddScoped<ICurrentUser>(_ => new FixedUser(userId))));
        return factory.CreateClient();
    }

    private sealed class FixedUser(Guid id) : ICurrentUser
    {
        public Guid Id { get; } = id;
    }

    [Fact]
    public async Task Import_returns_201_and_the_document_appears_in_list_and_can_be_read()
    {
        var created = await ImportAsync("en", UniqueText(), title: "  My text  ");

        Assert.Equal("My text", created.Title);
        Assert.Equal("en", created.Language);
        Assert.Equal(2, created.SectionCount);
        Assert.True(created.WordCount > 5);

        var list = await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents");
        Assert.Contains(list!, d => d.Id == created.Id && d.Title == "My text");

        var detail = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        Assert.Equal(2, detail!.Sections.Count);
    }

    [Fact]
    public async Task Import_without_a_title_uses_the_first_line()
    {
        var created = await ImportAsync("de", "## Eine Überschrift\n\nDas ist ein Satz.");

        Assert.Equal("Eine Überschrift", created.Title);
    }

    [Fact]
    public async Task Import_rejects_empty_text()
    {
        var response = await Client.PostAsJsonAsync("/api/documents", new { language = "en", text = " \n\t " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.EmptyText, await CodeOfAsync(response));
    }

    [Fact]
    public async Task Import_rejects_text_over_one_million_characters()
    {
        var response = await Client.PostAsJsonAsync(
            "/api/documents",
            new { language = "en", text = new string('a', 1_000_001) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.TextTooLong, await CodeOfAsync(response));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("DE")]
    [InlineData(null)]
    public async Task Import_rejects_an_unsupported_language(string? language)
    {
        var response = await Client.PostAsJsonAsync("/api/documents", new { language, text = "Hello there." });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.InvalidLanguage, await CodeOfAsync(response));
    }

    [Fact]
    public async Task Import_rejects_a_title_over_200_characters()
    {
        var response = await Client.PostAsJsonAsync(
            "/api/documents",
            new { language = "en", title = new string('t', 201), text = "Hello there." });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.TitleTooLong, await CodeOfAsync(response));
    }

    [Fact]
    public async Task Import_rejects_headings_without_body_text()
    {
        var response = await Client.PostAsJsonAsync("/api/documents", new { language = "en", text = "# Only\n\n# Headings" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.NoSentences, await CodeOfAsync(response));
    }

    [Fact]
    public async Task Import_rejects_a_missing_body_with_a_problem_response()
    {
        var response = await Client.PostAsync("/api/documents", new StringContent("", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Importing_the_same_text_again_returns_409_with_the_existing_id_even_with_another_title()
    {
        var text = UniqueText();
        var first = await ImportAsync("en", text, "One");

        var response = await Client.PostAsJsonAsync("/api/documents", new { language = "en", title = "Two", text = text + "\n\n" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(ErrorCodes.DuplicateDocument, json.RootElement.GetProperty("code").GetString());
        Assert.Equal(first.Id, json.RootElement.GetProperty("documentId").GetGuid());
    }

    [Fact]
    public async Task The_same_text_in_the_other_language_is_a_separate_document()
    {
        var text = UniqueText();
        var english = await ImportAsync("en", text);
        var german = await ImportAsync("de", text);

        Assert.NotEqual(english.Id, german.Id);
    }

    [Fact]
    public async Task The_same_text_can_be_imported_by_another_user()
    {
        var text = UniqueText();
        await ImportAsync("en", text);
        var other = await ClientForNewUserAsync();

        var response = await other.PostAsJsonAsync("/api/documents", new { language = "en", text });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Single(await other.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents") ?? []);
    }

    [Fact]
    public async Task Rename_changes_the_title_and_trims_it()
    {
        var created = await ImportAsync("en", UniqueText());

        var response = await Client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = "  New title " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var summary = await response.Content.ReadFromJsonAsync<DocumentSummaryResponse>();
        Assert.Equal("New title", summary!.Title);
        var detail = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        Assert.Equal("New title", detail!.Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Rename_rejects_an_empty_title(string? title)
    {
        var created = await ImportAsync("en", UniqueText());

        var response = await Client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.InvalidTitle, await CodeOfAsync(response));
    }

    [Fact]
    public async Task Rename_rejects_a_title_over_200_characters()
    {
        var created = await ImportAsync("en", UniqueText());

        var response = await Client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = new string('x', 201) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.InvalidTitle, await CodeOfAsync(response));
    }

    [Fact]
    public async Task Delete_removes_the_document_with_its_sections_and_sentences()
    {
        var created = await ImportAsync("en", UniqueText());

        var response = await Client.DeleteAsync($"/api/documents/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"/api/documents/{created.Id}")).StatusCode);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Sections.AnyAsync(s => s.DocumentId == created.Id));
        Assert.False(await db.Sentences.AnyAsync(s => s.Section.DocumentId == created.Id));
    }

    [Fact]
    public async Task Deleting_a_document_leaves_other_documents_untouched()
    {
        var kept = await ImportAsync("en", UniqueText());
        var removed = await ImportAsync("en", UniqueText());

        await Client.DeleteAsync($"/api/documents/{removed.Id}");

        var detail = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{kept.Id}");
        Assert.Equal(2, detail!.Sections.Count);
    }

    [Fact]
    public async Task Another_users_document_is_invisible_to_get_rename_and_delete()
    {
        var created = await ImportAsync("en", UniqueText());
        var other = await ClientForNewUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/documents/{created.Id}")).StatusCode);

        var rename = await other.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = "Hijacked" });
        Assert.Equal(HttpStatusCode.NotFound, rename.StatusCode);
        Assert.Equal(ErrorCodes.DocumentNotFound, await CodeOfAsync(rename));

        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/documents/{created.Id}")).StatusCode);

        var detail = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        Assert.NotEqual("Hijacked", detail!.Title);
    }

    // ---- Scenarios ported from the superseded alternative Slice 3 backend (PR #3), adapted to this API's contract. ----

    [Fact]
    public async Task Import_and_rename_accept_a_title_of_exactly_200_characters()
    {
        var title = new string('t', 200);
        var created = await ImportAsync("en", UniqueText(), title);
        Assert.Equal(200, created.Title.Length);

        var rename = await Client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = new string('r', 200) });

        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
    }

    [Fact]
    public async Task Import_reads_back_german_sentences_that_contain_abbreviations_and_ordinals()
    {
        var created = await ImportAsync("de", "Dr. Lehmann kam am 3. Mai an. Er blieb.");

        var detail = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        var section = await Client.GetFromJsonAsync<SectionResponse>(
            $"/api/documents/{created.Id}/sections/{detail!.Sections[0].Id}");

        Assert.Equal(["Dr. Lehmann kam am 3. Mai an.", "Er blieb."], section!.Sentences.Select(s => s.Text));
        Assert.Equal([0, 1], section.Sentences.Select(s => s.Order));
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    public async Task Malformed_or_wrongly_typed_bodies_are_400_problems_in_every_environment(string environment)
    {
        // Development is what `dotnet run` uses; by default it rethrows body-binding failures as 500.
        var client = fixture.Factory
            .WithWebHostBuilder(builder => builder.UseEnvironment(environment))
            .CreateClient();
        var id = (await ImportAsync("en", UniqueText())).Id;

        foreach (var body in new[] { "{ this is not json", "", "null", "[]", """{"language":5,"text":"x"}""" })
        {
            var post = await client.PostAsync("/api/documents", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
            Assert.True(post.StatusCode == HttpStatusCode.BadRequest, $"POST {body}: {(int)post.StatusCode}");
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOfAsync(post));

            var patch = await client.PatchAsync($"/api/documents/{id}", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
            Assert.True(patch.StatusCode == HttpStatusCode.BadRequest, $"PATCH {body}: {(int)patch.StatusCode}");

            var put = await client.PutAsync($"/api/documents/{id}/progress", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
            Assert.True(put.StatusCode == HttpStatusCode.BadRequest, $"PUT {body}: {(int)put.StatusCode}");
        }
    }

    [Fact]
    public async Task Rejected_imports_create_nothing()
    {
        var other = await ClientForNewUserAsync();

        foreach (var body in new object[]
        {
            new { language = "fr", text = "Text." },
            new { language = "de", text = "   " },
            new { language = "de", text = "# Only\n\n## headings" },
            new { language = "de", title = new string('t', 201), text = "Text." },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync("/api/documents", body)).StatusCode);
        }

        Assert.Empty(await other.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents") ?? []);
    }

    [Fact]
    public async Task Duplicate_detection_ignores_line_endings()
    {
        var text = UniqueText();
        var first = await ImportAsync("en", text);

        var response = await Client.PostAsJsonAsync("/api/documents", new { language = "en", text = text.Replace("\n", "\r\n") });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(first.Id, json.RootElement.GetProperty("documentId").GetGuid());
    }

    [Fact]
    public async Task Duplicate_detection_still_applies_after_the_document_was_renamed()
    {
        var text = UniqueText();
        var first = await ImportAsync("en", text, "Original");
        (await Client.PatchAsJsonAsync($"/api/documents/{first.Id}", new { title = "Renamed" })).EnsureSuccessStatusCode();

        var response = await Client.PostAsJsonAsync("/api/documents", new { language = "en", text });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(first.Id, json.RootElement.GetProperty("documentId").GetGuid());
    }

    [Fact]
    public async Task Concurrent_imports_of_the_same_text_create_one_document_and_conflict_for_the_rest()
    {
        var user = await ClientForNewUserAsync();
        var text = UniqueText();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => user.PostAsJsonAsync("/api/documents", new { language = "en", text })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var winner = Assert.Single(await user.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents") ?? []);
        foreach (var conflict in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
        {
            using var json = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync());
            Assert.Equal(ErrorCodes.DuplicateDocument, json.RootElement.GetProperty("code").GetString());
            Assert.Equal(winner.Id, json.RootElement.GetProperty("documentId").GetGuid());
        }
    }

    [Fact]
    public async Task Deleted_text_can_be_imported_again()
    {
        var text = UniqueText();
        var first = await ImportAsync("en", text);
        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/documents/{first.Id}")).StatusCode);

        var again = await ImportAsync("en", text);

        Assert.NotEqual(first.Id, again.Id);
    }

    [Fact]
    public async Task Deleting_twice_returns_404_the_second_time()
    {
        var created = await ImportAsync("en", UniqueText());

        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/documents/{created.Id}")).StatusCode);

        var second = await Client.DeleteAsync($"/api/documents/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        Assert.Equal(ErrorCodes.DocumentNotFound, await CodeOfAsync(second));
    }

    [Fact]
    public async Task Users_only_see_their_own_imports()
    {
        var mine = await ImportAsync("en", UniqueText());
        var other = await ClientForNewUserAsync();
        var theirsResponse = await other.PostAsJsonAsync("/api/documents", new { language = "en", text = UniqueText() });
        var theirs = (await theirsResponse.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!;

        var myList = await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents");
        var theirList = await other.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents");

        Assert.Contains(myList!, d => d.Id == mine.Id);
        Assert.DoesNotContain(myList!, d => d.Id == theirs.Id);
        Assert.Equal(theirs.Id, Assert.Single(theirList!).Id);
    }

    [Fact]
    public async Task Rename_and_delete_of_an_unknown_id_return_404()
    {
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await Client.PatchAsJsonAsync($"/api/documents/{id}", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.DeleteAsync($"/api/documents/{id}")).StatusCode);
    }
}
