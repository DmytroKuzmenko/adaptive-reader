using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace AdaptiveReader.Api.Tests;

/// <summary>The container image serves the compiled Angular app from wwwroot next to the API, on one origin.</summary>
[Collection(ApiCollection.Name)]
public sealed class SpaHostingTests : AuthTestBase, IDisposable
{
    private const string IndexHtml = "<!doctype html><html><body><app-root></app-root></body></html>";

    private readonly string _webRoot;

    public SpaHostingTests(ApiFixture fixture)
        : this(fixture, Directory.CreateTempSubdirectory("ar-wwwroot-").FullName)
    {
    }

    private SpaHostingTests(ApiFixture fixture, string webRoot)
        : base(fixture, builder => builder.UseWebRoot(webRoot))
    {
        _webRoot = webRoot;
        File.WriteAllText(Path.Combine(webRoot, "index.html"), IndexHtml);
        File.WriteAllText(Path.Combine(webRoot, "main-ABC123.js"), "console.log('app');");
        File.WriteAllText(Path.Combine(webRoot, "favicon.ico"), "icon");
    }

    public new void Dispose()
    {
        base.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/library")]
    [InlineData("/read/11111111-1111-1111-1111-111111111111/22222222-2222-2222-2222-222222222222")]
    [InlineData("/login")]
    public async Task Client_routes_get_the_app_shell_without_signing_in(string path)
    {
        var client = Factory.CreateBrowser();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(IndexHtml, await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Hashed_bundles_are_public_and_cached_for_a_year()
    {
        var client = Factory.CreateBrowser();

        var response = await client.GetAsync("/main-ABC123.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("immutable", response.Headers.CacheControl?.ToString());
        Assert.Equal("console.log('app');", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_missing_file_is_never_the_app_shell()
    {
        var anonymous = Factory.CreateBrowser();
        var signedIn = await SignedInBrowserAsync();

        // Nothing matches, so the deny-by-default policy answers anonymous callers (401); signed-in callers see a plain 404.
        foreach (var path in new[] { "/missing-file.js", "/assets/logo.png" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
            var response = await signedIn.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain("app-root", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Unknown_api_paths_never_return_the_app_shell()
    {
        var anonymous = Factory.CreateBrowser();
        var signedIn = await SignedInBrowserAsync();

        // Anonymous: 401 (the fallback policy), so route existence is not revealed.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/nope")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api")).StatusCode);

        var response = await signedIn.GetAsync("/api/nope");
        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not_found");
        Assert.DoesNotContain("app-root", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_api_and_the_shell_share_one_origin_so_the_cookie_is_enough()
    {
        var client = Factory.CreateBrowser();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/library")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/documents")).StatusCode);

        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/me"));
        Assert.True(json.RootElement.TryGetProperty("id", out _));
    }

    [Fact]
    public async Task No_cors_headers_are_ever_sent()
    {
        var client = await SignedInBrowserAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }
}
