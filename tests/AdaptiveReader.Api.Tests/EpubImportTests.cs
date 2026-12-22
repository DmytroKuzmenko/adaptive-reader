using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Tests.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S1a: <c>POST /api/documents/epub</c>.</summary>
[Collection(ApiCollection.Name)]
public sealed class EpubImportTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Documents.Where(d => _created.Contains(d.Id)).ExecuteDeleteAsync();
    }

    /// <summary>A two-chapter book whose text is unique to the call, so duplicate checks do not interfere.</summary>
    private static TestEpub Book(string language = "de", string? title = "Ein synthetisches Buch")
    {
        var marker = Guid.NewGuid().ToString("N");
        return new TestEpub { Language = language, Title = title }
            .Chapter("1.xhtml", $"<p>Der Hund schläft. Die Katze spielt {marker}.</p>", "Kapitel 1")
            .Chapter("2.xhtml", "<p>Am Abend regnete es. Niemand ging hinaus.</p>", "Kapitel 2");
    }

    private static MultipartFormDataContent Form(byte[] file, string? language = null, string? title = null)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/epub+zip");
        form.Add(content, "file", "book.epub");
        if (language is not null)
        {
            form.Add(new StringContent(language), "language");
        }

        if (title is not null)
        {
            form.Add(new StringContent(title), "title");
        }

        return form;
    }

    private async Task<HttpResponseMessage> UploadAsync(MultipartFormDataContent form, bool csrfHeader = true, HttpClient? client = null)
    {
        client ??= fixture.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/documents/epub") { Content = form };
        if (csrfHeader)
        {
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        }

        var response = await client.SendAsync(request);
        // Re-wrap the body so the tests can read it after the request (and its content) are disposed.
        var body = await response.Content.ReadAsStringAsync();
        var mediaType = response.Content.Headers.ContentType?.MediaType ?? "application/json";
        response.Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            _created.Add(JsonSerializer.Deserialize<CreatedDocumentResponse>(body, JsonSerializerOptions.Web)!.Id);
        }

        return response;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Upload_creates_a_document_with_one_section_per_chapter_and_the_metadata_title()
    {
        var response = await UploadAsync(Form(Book().Build(), language: "de"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!;
        Assert.Equal("Ein synthetisches Buch", created.Title);
        Assert.Equal("de", created.Language);
        Assert.Equal(2, created.SectionCount);

        var detail = await fixture.CreateClient().GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}");
        Assert.Equal(["Kapitel 1", "Kapitel 2"], detail!.Sections.Select(s => s.Title));
    }

    [Fact]
    public async Task Language_comes_from_the_book_when_not_chosen_and_a_given_title_wins()
    {
        var response = await UploadAsync(Form(Book(language: "en-GB").Build(), title: "  My own title "));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!;
        Assert.Equal("en", created.Language);
        Assert.Equal("My own title", created.Title);
    }

    [Fact]
    public async Task A_book_in_another_language_needs_an_explicit_choice()
    {
        var bytes = Book(language: "fr").Build();

        await AssertProblemAsync(await UploadAsync(Form(bytes)), HttpStatusCode.BadRequest, ErrorCodes.InvalidLanguage);
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(Form(bytes, language: "en"))).StatusCode);
    }

    [Fact]
    public async Task An_invalid_language_value_is_400() =>
        await AssertProblemAsync(await UploadAsync(Form(Book().Build(), language: "fr")), HttpStatusCode.BadRequest, ErrorCodes.InvalidLanguage);

    [Fact]
    public async Task The_same_book_twice_is_a_duplicate_with_the_existing_id()
    {
        var bytes = Book().Build();
        var first = await (await UploadAsync(Form(bytes, "de"))).Content.ReadFromJsonAsync<CreatedDocumentResponse>();

        var second = await UploadAsync(Form(bytes, "de"));

        await AssertProblemAsync(second, HttpStatusCode.Conflict, ErrorCodes.DuplicateDocument);
        using var json = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(first!.Id, json.RootElement.GetProperty("documentId").GetGuid());
    }

    [Fact]
    public async Task Pasting_the_converted_text_first_makes_the_upload_a_duplicate()
    {
        var bytes = Book().Build();
        var text = EpubConverter.Convert(new MemoryStream(bytes)).Text;
        var pasted = await fixture.CreateClient().PostAsJsonAsync("/api/documents", new { language = "de", text });
        Assert.Equal(HttpStatusCode.Created, pasted.StatusCode);
        _created.Add((await pasted.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!.Id);

        await AssertProblemAsync(await UploadAsync(Form(bytes, "de")), HttpStatusCode.Conflict, ErrorCodes.DuplicateDocument);
    }

    [Theory]
    [InlineData("not a zip at all")]
    [InlineData("")]
    public async Task A_file_that_is_not_an_epub_is_400_epub_invalid(string content) =>
        await AssertProblemAsync(
            await UploadAsync(Form(System.Text.Encoding.UTF8.GetBytes(content), "de")),
            HttpStatusCode.BadRequest,
            ErrorCodes.EpubInvalid);

    [Fact]
    public async Task A_missing_file_is_400_epub_invalid()
    {
        var form = new MultipartFormDataContent { { new StringContent("de"), "language" } };

        await AssertProblemAsync(await UploadAsync(form), HttpStatusCode.BadRequest, ErrorCodes.EpubInvalid);
    }

    [Fact]
    public async Task A_book_with_only_images_is_400_no_sentences_or_empty()
    {
        var bytes = new TestEpub().Chapter("a.xhtml", "<img src=\"p.jpg\"/>", "Pictures").Build();

        var response = await UploadAsync(Form(bytes, "en"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(ErrorCodes.EmptyText, json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_file_over_20_mb_is_400_file_too_large()
    {
        var bytes = new byte[(int)EpubLimits.MaxFileBytes + 1];

        await AssertProblemAsync(await UploadAsync(Form(bytes, "de")), HttpStatusCode.BadRequest, ErrorCodes.FileTooLarge);
    }

    [Fact]
    public async Task A_request_over_the_server_limit_is_413_file_too_large()
    {
        var bytes = new byte[(int)EpubLimits.MaxRequestBytes + 1024];

        await AssertProblemAsync(await UploadAsync(Form(bytes, "de")), HttpStatusCode.RequestEntityTooLarge, ErrorCodes.FileTooLarge);
    }

    [Fact]
    public async Task The_upload_requires_the_csrf_header() =>
        await AssertProblemAsync(
            await UploadAsync(Form(Book().Build(), "de"), csrfHeader: false),
            HttpStatusCode.BadRequest,
            ErrorCodes.CsrfHeaderMissing);

    [Fact]
    public async Task The_upload_requires_authentication() =>
        await AssertProblemAsync(
            await UploadAsync(Form(Book().Build(), "de"), client: fixture.CreateAnonymousClient()),
            HttpStatusCode.Unauthorized,
            ErrorCodes.Unauthenticated);
}
