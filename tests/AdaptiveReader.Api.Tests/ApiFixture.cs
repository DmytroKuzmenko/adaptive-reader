using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Starts one PostgreSQL container and one application host (migrated and seeded) for the whole test run, and signs
/// in once. <see cref="CreateClient"/> returns clients that carry that cookie.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Password = "test-password";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    // Shared by every host created from the factory (including WithWebHostBuilder variants), so one cookie is valid
    // everywhere, exactly as after a container restart with the keys volume.
    private readonly string _keysDirectory = Path.Combine(Path.GetTempPath(), "adaptive-reader-tests-" + Guid.NewGuid().ToString("N"));

    private string _authCookie = string.Empty;

    public ApiFactory Factory { get; private set; } = null!;

    /// <summary>A client of <paramref name="factory"/> (default: <see cref="Factory"/>) signed in as the owner.</summary>
    public HttpClient CreateClient(WebApplicationFactory<Program>? factory = null)
    {
        var client = (factory ?? Factory).CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", _authCookie);
        return client;
    }

    /// <summary>A client without any cookie.</summary>
    public HttpClient CreateAnonymousClient(WebApplicationFactory<Program>? factory = null) =>
        (factory ?? Factory).CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        Factory = new ApiFactory(_postgres.GetConnectionString(), _keysDirectory);

        // Creating the client starts the host, which applies the migrations and seeds the sample documents.
        using var client = CreateAnonymousClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { password = Password });
        response.EnsureSuccessStatusCode();
        _authCookie = AuthCookieFrom(response);
    }

    /// <summary>The <c>name=value</c> pair of the auth cookie set by a login response.</summary>
    public static string AuthCookieFrom(HttpResponseMessage response)
    {
        var header = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            h => h.StartsWith("adaptive_reader_auth=", StringComparison.Ordinal));
        return header.Split(';')[0];
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        await _postgres.DisposeAsync();
        if (Directory.Exists(_keysDirectory))
        {
            Directory.Delete(_keysDirectory, recursive: true);
        }
    }
}

public sealed class ApiFactory(string connectionString, string keysDirectory) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Auth:Password", ApiFixture.Password);
        builder.UseSetting("Auth:KeysDirectory", keysDirectory);
        // The shared host must not trip the login limit; AuthEndpointsTests checks the limit on its own host.
        builder.UseSetting("Auth:LoginPermitLimit", "1000");
        // A price for the fake model, so cost estimates are exercised (D16). Not a real price.
        builder.UseSetting("Providers:Pricing:Models:fake-explainer:InputPerMillionTokens", "1");
        builder.UseSetting("Providers:Pricing:Models:fake-explainer:OutputPerMillionTokens", "2");
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}
