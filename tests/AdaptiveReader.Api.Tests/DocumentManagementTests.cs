using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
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

    [Fact]
    public async Task Rename_and_delete_of_an_unknown_id_return_404()
    {
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await Client.PatchAsJsonAsync($"/api/documents/{id}", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.DeleteAsync($"/api/documents/{id}")).StatusCode);
    }
}
