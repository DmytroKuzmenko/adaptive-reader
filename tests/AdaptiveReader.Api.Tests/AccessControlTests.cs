using System.Net;
using System.Net.Http.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Deny by default: every /api endpoint needs the cookie except the explicit allow-list, and a signed-in user only ever
/// reaches their own data. These tests use the real cookie authentication.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AccessControlTests(ApiFixture fixture) : AuthTestBase(fixture), IAsyncLifetime
{
    private static readonly string[] AnonymousApiRoutes = ["/api/health", "/api/auth/login", "/api/auth/logout"];

    private readonly List<Guid> _createdDocuments = [];
    private readonly List<Guid> _createdUsers = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = Fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Documents.Where(d => _createdDocuments.Contains(d.Id)).ExecuteDeleteAsync();
        await db.Users.Where(u => _createdUsers.Contains(u.Id)).ExecuteDeleteAsync();
    }

    private IEnumerable<RouteEndpoint> ApiEndpoints()
    {
        using var _ = Factory.CreateClient(); // starts the host
        return Factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api", StringComparison.Ordinal) == true)
            .ToList();
    }

    [Fact]
    public void Every_api_endpoint_declares_authorization_unless_it_is_on_the_anonymous_allow_list()
    {
        var endpoints = ApiEndpoints().ToList();
        Assert.True(endpoints.Count >= 12, "Expected the document, me, auth and health endpoints plus the /api fallback.");

        foreach (var endpoint in endpoints)
        {
            var route = endpoint.RoutePattern.RawText!;
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var requiresAuth = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0;

            if (AnonymousApiRoutes.Contains(route))
            {
                Assert.True(anonymous, $"{route} is expected to be anonymous.");
            }
            else
            {
                Assert.False(anonymous, $"{route} must not be anonymous.");
                Assert.True(requiresAuth, $"{route} does not declare RequireAuthorization (it would rely on the fallback policy alone).");
            }
        }
    }

    [Fact]
    public async Task Every_api_endpoint_answers_401_to_an_anonymous_caller()
    {
        var client = Factory.CreateBrowser();
        var checkedRoutes = 0;

        foreach (var endpoint in ApiEndpoints())
        {
            var route = endpoint.RoutePattern.RawText!;
            if (AnonymousApiRoutes.Contains(route))
            {
                continue;
            }

            var path = System.Text.RegularExpressions.Regex.Replace(route, @"\{[^}]+\}", Guid.NewGuid().ToString());
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET", "POST", "PUT", "PATCH", "DELETE"];
            foreach (var method in methods)
            {
                var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (method is "POST" or "PUT" or "PATCH")
                {
                    request.Content = JsonContent.Create(new { });
                }

                var response = await client.SendAsync(request);
                await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
                checkedRoutes++;
            }
        }

        Assert.True(checkedRoutes >= 10, $"Only {checkedRoutes} protected route/method pairs were exercised.");
    }

    [Theory]
    [InlineData("/api/documents")]
    [InlineData("/api/me")]
    [InlineData("/api/does-not-exist")]
    [InlineData("/api/documents/not-a-guid")]
    [InlineData("/openapi/v1.json")]
    public async Task Concrete_paths_are_401_for_anonymous_callers_including_unknown_ones(string path)
    {
        var client = Factory.CreateBrowser();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Health_stays_anonymous()
    {
        var client = Factory.CreateBrowser();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_signed_in_user_reaches_the_existing_endpoints_end_to_end()
    {
        var client = await SignedInBrowserAsync();

        var list = await client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents");
        Assert.Contains(list!, d => d.Language == "de");

        var text = $"# Auth flow {Guid.NewGuid():N}\n\nFirst sentence here. Second sentence follows.";
        var create = await client.PostAsJsonAsync("/api/documents", new { language = "en", title = (string?)null, text });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = (await create.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!;
        _createdDocuments.Add(created.Id);

        var detail = (await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{created.Id}"))!;
        var section = (await client.GetFromJsonAsync<SectionResponse>($"/api/documents/{created.Id}/sections/{detail.Sections[0].Id}"))!;
        Assert.Equal(2, section.Sentences.Count);

        var progress = await client.PutAsJsonAsync(
            $"/api/documents/{created.Id}/progress",
            new { sectionId = section.Id, sentenceId = section.Sentences[1].Id });
        Assert.Equal(HttpStatusCode.OK, progress.StatusCode);

        var rename = await client.PatchAsJsonAsync($"/api/documents/{created.Id}", new { title = "Renamed" });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/documents/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/documents/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task Another_users_documents_are_404_and_absent_from_the_list_even_when_signed_in()
    {
        var otherUserId = Guid.CreateVersion7();
        Document foreign;
        await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = otherUserId, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            foreign = DocumentImporter.Import(otherUserId, DocumentLanguage.En, $"# Private {Guid.NewGuid():N}\n\nA private sentence. Another one.");
            db.Documents.Add(foreign);
            await db.SaveChangesAsync();
        }

        _createdUsers.Add(otherUserId);
        _createdDocuments.Add(foreign.Id);
        var client = await SignedInBrowserAsync();
        var section = foreign.Sections.First();
        var sentence = section.Sentences.First();

        var list = await client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents");
        Assert.DoesNotContain(list!, d => d.Id == foreign.Id);
        await AssertProblemAsync(await client.GetAsync($"/api/documents/{foreign.Id}"), HttpStatusCode.NotFound, ErrorCodes.DocumentNotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/documents/{foreign.Id}/sections/{section.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/api/documents/{foreign.Id}", new { title = "Mine now" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync($"/api/documents/{foreign.Id}/progress", new { sectionId = section.Id, sentenceId = sentence.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/documents/{foreign.Id}")).StatusCode);

        await using var verify = Fixture.Factory.Services.CreateAsyncScope();
        var check = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await check.Documents.AsNoTracking().SingleAsync(d => d.Id == foreign.Id);
        Assert.Equal(foreign.Title, stored.Title);
        Assert.False(await check.ReadingProgress.AnyAsync(p => p.DocumentId == foreign.Id));
    }

    [Fact]
    public async Task The_session_acts_as_the_one_user_whatever_the_request_claims()
    {
        var client = await SignedInBrowserAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("X-User-Id", Guid.NewGuid().ToString());
        request.Headers.Add("X-Test-User", Guid.NewGuid().ToString());

        var me = await (await client.SendAsync(request)).Content.ReadFromJsonAsync<MeResponse>();

        Assert.Equal(SeededUser.Id, me!.Id);
    }
}
