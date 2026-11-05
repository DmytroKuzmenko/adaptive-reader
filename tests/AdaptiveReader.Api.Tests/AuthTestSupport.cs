using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdaptiveReader.Api.Tests;

/// <summary>A fresh application host per test, so every test also gets its own login rate-limit window.</summary>
public abstract class AuthTestBase(ApiFixture fixture, Action<Microsoft.AspNetCore.Hosting.IWebHostBuilder>? configure = null) : IDisposable
{
    protected ApiFixture Fixture { get; } = fixture;

    protected RealAuthFactory Factory { get; } = fixture.CreateRealAuthFactory(configure);

    public void Dispose() => Factory.Dispose();

    protected static Task<HttpResponseMessage> LoginAsync(HttpClient client, string? password = TestHost.Password, string? remoteIp = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { password }) };
        if (remoteIp is not null)
        {
            request.Headers.Add(TestHost.RemoteIpHeader, remoteIp);
        }

        return client.SendAsync(request);
    }

    protected async Task<HttpClient> SignedInBrowserAsync()
    {
        var client = Factory.CreateBrowser();
        var response = await LoginAsync(client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    protected static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("code").GetString();
    }

    protected static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, await CodeOfAsync(response));
    }
}
