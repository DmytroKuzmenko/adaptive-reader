using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class DocumentEndpointsTests(ApiFixture fixture)
{
    private HttpClient Client => fixture.CreateClient();

    private async Task<List<DocumentSummaryResponse>> ListDocumentsAsync()
    {
        var documents = await Client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents");
        return Assert.IsType<List<DocumentSummaryResponse>>(documents);
    }

    private async Task<DocumentSummaryResponse> GetSeededAsync(string language) =>
        Assert.Single(await ListDocumentsAsync(), d => d.Language == language);

    [Fact]
    public async Task Health_reports_ok_when_the_database_is_reachable()
    {
        var response = await Client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.Equal("ok", body?.Status);
        Assert.True(body!.AppliedMigrations >= 6, "every migration of the code is applied");
    }

    [Fact]
    public async Task List_returns_the_seeded_german_and_english_documents()
    {
        var documents = await ListDocumentsAsync();

        Assert.Equal(2, documents.Count);
        Assert.Equal(new[] { "de", "en" }, documents.Select(d => d.Language).Order());
        Assert.Contains(documents, d => d.Title == "Der kleine Hafen");
        Assert.Contains(documents, d => d.Title == "The Lighthouse Keeper");
        Assert.All(documents, d =>
        {
            Assert.NotEqual(Guid.Empty, d.Id);
            Assert.Equal(3, d.SectionCount);
            Assert.True(d.WordCount > 100);
        });
    }

    [Fact]
    public async Task List_uses_camel_case_json_property_names()
    {
        using var json = JsonDocument.Parse(await Client.GetStringAsync("/api/documents"));

        var first = json.RootElement[0];
        foreach (var name in new[] { "id", "title", "language", "wordCount", "sectionCount", "createdAt" })
        {
            Assert.True(first.TryGetProperty(name, out _), $"Missing property '{name}'.");
        }
    }

    [Fact]
    public async Task Document_detail_lists_sections_in_order_with_sentence_counts()
    {
        var summary = await GetSeededAsync("de");

        var document = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{summary.Id}");

        Assert.NotNull(document);
        Assert.Equal(summary.Id, document.Id);
        Assert.Equal("Der kleine Hafen", document.Title);
        Assert.Equal("de", document.Language);
        Assert.Equal(summary.WordCount, document.WordCount);
        Assert.Equal(new[] { 0, 1, 2 }, document.Sections.Select(s => s.Order));
        Assert.Equal(new[] { "Der kleine Hafen", "Kapitel 1", "Kapitel 2" }, document.Sections.Select(s => s.Title));
        Assert.All(document.Sections, s => Assert.True(s.SentenceCount > 0));
    }

    [Fact]
    public async Task German_section_returns_ordered_sentences_split_by_the_documented_rules()
    {
        var section = await GetFirstSectionAsync("de");

        Assert.Equal("Der kleine Hafen", section.Title);
        Assert.Null(section.PreviousSectionId);
        Assert.NotNull(section.NextSectionId);
        Assert.Equal(new[] { 0, 1, 2 }, section.Sentences.Select(s => s.Order));
        Assert.Equal(new[] { 0, 0, 0 }, section.Sentences.Select(s => s.ParagraphIndex));
        // "Dr." and "3." are not sentence boundaries (MVP_SPEC S3).
        Assert.Equal(
            new[]
            {
                "Dr. Brandt kam am 3. Oktober in Altenau an.",
                "Der Zug hatte Verspätung, aber das störte ihn nicht.",
                "Er wollte ohnehin zuerst zum Hafen gehen.",
            },
            section.Sentences.Select(s => s.Text));
    }

    [Fact]
    public async Task English_section_returns_dialogue_sentences_with_paragraph_indexes()
    {
        var summary = await GetSeededAsync("en");
        var document = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{summary.Id}");
        var chapterOne = await GetSectionAsync(summary.Id, document!.Sections[1].Id);

        Assert.Equal("Chapter 1", chapterOne.Title);
        Assert.Equal(document.Sections[0].Id, chapterOne.PreviousSectionId);
        Assert.Equal(document.Sections[2].Id, chapterOne.NextSectionId);
        Assert.Equal(document.Sections[1].SentenceCount, chapterOne.Sentences.Count);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, chapterOne.Sentences.Take(5).Select(s => s.Order));
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 1, 1, 1, 2, 2 }, chapterOne.Sentences.Select(s => s.ParagraphIndex));
        Assert.Equal("\"Are you Mr. Hale?\" she called.", chapterOne.Sentences[2].Text);
        Assert.Equal("A girl jumped onto the landing and waved.", chapterOne.Sentences[1].Text);
    }

    [Fact]
    public async Task Sections_chain_through_previous_and_next_ids_and_sentences_are_ordered()
    {
        var summary = await GetSeededAsync("en");
        var document = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{summary.Id}");

        Guid? previousId = null;
        for (var i = 0; i < document!.Sections.Count; i++)
        {
            var section = await GetSectionAsync(summary.Id, document.Sections[i].Id);

            Assert.Equal(i, section.Order);
            Assert.Equal(previousId, section.PreviousSectionId);
            Guid? expectedNextId = i + 1 < document.Sections.Count ? document.Sections[i + 1].Id : null;
            Assert.Equal(expectedNextId, section.NextSectionId);
            Assert.Equal(Enumerable.Range(0, section.Sentences.Count), section.Sentences.Select(s => s.Order));
            Assert.Equal(section.Sentences.Select(s => s.ParagraphIndex).Order(), section.Sentences.Select(s => s.ParagraphIndex));
            Assert.All(section.Sentences, s => Assert.DoesNotContain('\r', s.Text));
            previousId = section.Id;
        }
    }

    [Fact]
    public async Task Section_json_uses_the_documented_property_names()
    {
        var summary = await GetSeededAsync("en");
        var document = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{summary.Id}");

        using var json = JsonDocument.Parse(
            await Client.GetStringAsync($"/api/documents/{summary.Id}/sections/{document!.Sections[0].Id}"));

        var root = json.RootElement;
        foreach (var name in new[] { "id", "documentId", "order", "title", "previousSectionId", "nextSectionId", "sentences" })
        {
            Assert.True(root.TryGetProperty(name, out _), $"Missing property '{name}'.");
        }

        var sentence = root.GetProperty("sentences")[0];
        foreach (var name in new[] { "id", "order", "paragraphIndex", "text" })
        {
            Assert.True(sentence.TryGetProperty(name, out _), $"Missing property '{name}'.");
        }
    }

    [Fact]
    public async Task Unknown_document_returns_404_problem_details_with_a_stable_code()
    {
        var response = await Client.GetAsync($"/api/documents/{Guid.NewGuid()}");

        await AssertProblemAsync(response, ErrorCodes.DocumentNotFound);
    }

    [Fact]
    public async Task Section_of_an_unknown_document_returns_document_not_found()
    {
        var response = await Client.GetAsync($"/api/documents/{Guid.NewGuid()}/sections/{Guid.NewGuid()}");

        await AssertProblemAsync(response, ErrorCodes.DocumentNotFound);
    }

    [Fact]
    public async Task Unknown_section_returns_section_not_found()
    {
        var summary = await GetSeededAsync("de");

        var response = await Client.GetAsync($"/api/documents/{summary.Id}/sections/{Guid.NewGuid()}");

        await AssertProblemAsync(response, ErrorCodes.SectionNotFound);
    }

    [Fact]
    public async Task Section_of_a_different_document_returns_section_not_found()
    {
        var german = await GetSeededAsync("de");
        var english = await GetSeededAsync("en");
        var englishDocument = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{english.Id}");

        var response = await Client.GetAsync($"/api/documents/{german.Id}/sections/{englishDocument!.Sections[0].Id}");

        await AssertProblemAsync(response, ErrorCodes.SectionNotFound);
    }

    [Fact]
    public async Task Malformed_ids_and_unknown_routes_return_404_problem_details()
    {
        await AssertProblemAsync(await Client.GetAsync("/api/documents/not-a-guid"), ErrorCodes.NotFound);
        await AssertProblemAsync(await Client.GetAsync("/api/nope"), ErrorCodes.NotFound);
    }

    [Fact]
    public async Task Documents_of_another_user_are_not_found_and_not_listed()
    {
        var otherUserId = Guid.CreateVersion7();
        Document foreign;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = otherUserId, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            foreign = DocumentImporter.Import(otherUserId, DocumentLanguage.En, "A private text. Nobody else may read it.");
            db.Documents.Add(foreign);
            await db.SaveChangesAsync();
        }

        Assert.DoesNotContain(await ListDocumentsAsync(), d => d.Id == foreign.Id);
        await AssertProblemAsync(await Client.GetAsync($"/api/documents/{foreign.Id}"), ErrorCodes.DocumentNotFound);
        await AssertProblemAsync(
            await Client.GetAsync($"/api/documents/{foreign.Id}/sections/{foreign.Sections[0].Id}"),
            ErrorCodes.DocumentNotFound);
    }

    private async Task<SectionResponse> GetFirstSectionAsync(string language)
    {
        var summary = await GetSeededAsync(language);
        var document = await Client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{summary.Id}");
        return await GetSectionAsync(summary.Id, document!.Sections[0].Id);
    }

    private async Task<SectionResponse> GetSectionAsync(Guid documentId, Guid sectionId)
    {
        var section = await Client.GetFromJsonAsync<SectionResponse>($"/api/documents/{documentId}/sections/{sectionId}");
        return Assert.IsType<SectionResponse>(section);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, string expectedCode)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(404, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(expectedCode, json.RootElement.GetProperty("code").GetString());
    }
}
