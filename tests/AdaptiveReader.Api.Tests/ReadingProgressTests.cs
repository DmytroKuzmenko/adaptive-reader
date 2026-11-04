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

/// <summary>Reading progress (Slice 4). Progress rows and documents created here are removed afterwards.</summary>
[Collection(ApiCollection.Name)]
public sealed class ReadingProgressTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _createdDocuments = [];
    private readonly List<Guid> _createdUsers = [];
    private readonly List<Guid> _touchedSeededDocuments = [];

    private HttpClient Client => fixture.Factory.CreateClient();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.ReadingProgress.Where(p => _touchedSeededDocuments.Contains(p.DocumentId)).ExecuteDeleteAsync();
        await db.Documents.Where(d => _createdDocuments.Contains(d.Id)).ExecuteDeleteAsync();
        await db.Users.Where(u => _createdUsers.Contains(u.Id)).ExecuteDeleteAsync();
    }

    /// <summary>A document with sections of 2, 3 and 1 sentences (6 in total).</summary>
    private async Task<DocumentResponse> ImportSixSentencesAsync(HttpClient? client = null)
    {
        var text = $"# Part {Guid.NewGuid():N}\n\nAlpha one. Alpha two.\n\n# Middle\n\nBeta one. Beta two. Beta three.\n\n# End\n\nGamma one.";
        var response = await (client ?? Client).PostAsJsonAsync("/api/documents", new { language = "en", text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!;
        _createdDocuments.Add(created.Id);
        return (await (client ?? Client).GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}"))!;
    }

    private async Task<SectionResponse> GetSectionAsync(DocumentResponse document, int order, HttpClient? client = null) =>
        (await (client ?? Client).GetFromJsonAsync<SectionResponse>(
            $"/api/documents/{document.Id}/sections/{document.Sections[order].Id}"))!;

    private Task<HttpResponseMessage> PutAsync(Guid documentId, Guid sectionId, Guid sentenceId, HttpClient? client = null) =>
        (client ?? Client).PutAsJsonAsync($"/api/documents/{documentId}/progress", new { sectionId, sentenceId });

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
    public async Task A_document_that_was_never_read_has_no_progress()
    {
        var document = await ImportSixSentencesAsync();

        Assert.Null(document.Progress);
        var summary = (await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"))!.Single(d => d.Id == document.Id);
        Assert.Null(summary.Progress);
    }

    [Fact]
    public async Task Saving_progress_returns_the_percentage_and_is_visible_in_detail_and_list()
    {
        var document = await ImportSixSentencesAsync();
        var middle = await GetSectionAsync(document, 1);

        // Third sentence of the second section: 2 + 2 + 1 = 5 of 6 -> 83.
        var response = await PutAsync(document.Id, middle.Id, middle.Sentences[2].Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<ProgressResponse>())!;
        Assert.Equal(83, saved.Percent);
        Assert.Equal(middle.Id, saved.SectionId);
        Assert.Equal(middle.Sentences[2].Id, saved.SentenceId);

        var detail = (await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{document.Id}"))!;
        Assert.Equal(middle.Sentences[2].Id, detail.Progress!.SentenceId);
        Assert.Equal(83, detail.Progress.Percent);

        var summary = (await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"))!.Single(d => d.Id == document.Id);
        Assert.Equal(83, summary.Progress!.Percent);
        Assert.Equal(saved.UpdatedAt, summary.Progress.UpdatedAt);
    }

    [Fact]
    public async Task The_last_sentence_gives_100_percent()
    {
        var document = await ImportSixSentencesAsync();
        var last = await GetSectionAsync(document, 2);

        var saved = (await (await PutAsync(document.Id, last.Id, last.Sentences[0].Id)).Content.ReadFromJsonAsync<ProgressResponse>())!;

        Assert.Equal(100, saved.Percent);
    }

    [Fact]
    public async Task Saving_again_overwrites_the_position_without_creating_a_second_row()
    {
        var document = await ImportSixSentencesAsync();
        var first = await GetSectionAsync(document, 0);
        var second = await GetSectionAsync(document, 1);

        await PutAsync(document.Id, second.Id, second.Sentences[0].Id);
        var saved = (await (await PutAsync(document.Id, first.Id, first.Sentences[1].Id)).Content.ReadFromJsonAsync<ProgressResponse>())!;

        Assert.Equal(first.Sentences[1].Id, saved.SentenceId);
        Assert.Equal(33, saved.Percent);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.ReadingProgress.CountAsync(p => p.DocumentId == document.Id));
    }

    [Fact]
    public async Task A_sentence_from_another_section_is_rejected()
    {
        var document = await ImportSixSentencesAsync();
        var first = await GetSectionAsync(document, 0);
        var second = await GetSectionAsync(document, 1);

        var response = await PutAsync(document.Id, first.Id, second.Sentences[0].Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(ErrorCodes.InvalidPosition, json.RootElement.GetProperty("code").GetString());
        Assert.Null((await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{document.Id}"))!.Progress);
    }

    [Fact]
    public async Task A_section_or_sentence_of_another_document_is_rejected()
    {
        var document = await ImportSixSentencesAsync();
        var other = await ImportSixSentencesAsync();
        var otherSection = await GetSectionAsync(other, 0);

        var response = await PutAsync(document.Id, otherSection.Id, otherSection.Sentences[0].Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(document.Id, Guid.NewGuid(), Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task Another_users_document_returns_404_and_is_not_changed()
    {
        var document = await ImportSixSentencesAsync();
        var section = await GetSectionAsync(document, 0);
        var other = await ClientForNewUserAsync();

        var response = await PutAsync(document.Id, section.Id, section.Sentences[0].Id, other);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.ReadingProgress.AnyAsync(p => p.DocumentId == document.Id));
    }

    [Fact]
    public async Task Progress_of_one_user_is_invisible_to_another_users_view_of_the_same_text()
    {
        var mine = await ImportSixSentencesAsync();
        var section = await GetSectionAsync(mine, 0);
        await PutAsync(mine.Id, section.Id, section.Sentences[0].Id);
        var other = await ClientForNewUserAsync();

        var list = (await other.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"))!;

        Assert.Empty(list);
    }

    [Fact]
    public async Task Unknown_document_returns_404()
    {
        var response = await PutAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_list_is_ordered_by_last_activity_with_creation_time_as_fallback()
    {
        var older = await ImportSixSentencesAsync();
        var newer = await ImportSixSentencesAsync();
        var olderSection = await GetSectionAsync(older, 0);

        // Neither has progress: the newer document comes first.
        var before = (await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"))!.Select(d => d.Id).ToList();
        Assert.True(before.IndexOf(newer.Id) < before.IndexOf(older.Id));

        // Reading the older one moves it to the top.
        await PutAsync(older.Id, olderSection.Id, olderSection.Sentences[0].Id);
        var after = (await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"))!.Select(d => d.Id).ToList();
        Assert.Equal(older.Id, after[0]);
        Assert.Equal(newer.Id, after[1]);
    }

    [Fact]
    public async Task Get_endpoints_never_change_stored_progress()
    {
        var document = await ImportSixSentencesAsync();
        var section = await GetSectionAsync(document, 1);
        await PutAsync(document.Id, section.Id, section.Sentences[1].Id);
        var seeded = (await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"))!.First(d => d.Id != document.Id);
        _touchedSeededDocuments.Add(seeded.Id);

        async Task<List<(Guid, Guid, Guid, DateTimeOffset)>> SnapshotAsync()
        {
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.ReadingProgress.AsNoTracking().OrderBy(p => p.DocumentId).ToListAsync();
            return rows.Select(p => (p.DocumentId, p.SectionId, p.SentenceId, p.UpdatedAt)).ToList();
        }

        var before = await SnapshotAsync();

        await Client.GetAsync("/api/documents");
        await Client.GetAsync($"/api/documents/{document.Id}");
        await Client.GetAsync($"/api/documents/{seeded.Id}");
        await Client.GetAsync($"/api/documents/{document.Id}/sections/{document.Sections[2].Id}");

        Assert.Equal(before, await SnapshotAsync());
        Assert.DoesNotContain(await SnapshotAsync(), r => r.Item1 == seeded.Id);
    }

    [Fact]
    public async Task Deleting_a_document_removes_its_progress()
    {
        var document = await ImportSixSentencesAsync();
        var section = await GetSectionAsync(document, 0);
        await PutAsync(document.Id, section.Id, section.Sentences[0].Id);

        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/documents/{document.Id}")).StatusCode);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.ReadingProgress.AnyAsync(p => p.DocumentId == document.Id));
    }
}
