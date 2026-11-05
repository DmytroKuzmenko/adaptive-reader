using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Testcontainers.PostgreSql;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Starts one PostgreSQL container and one application host (migrated and seeded) for the whole test run.
/// Set <c>TEST_POSTGRES_CONNECTION</c> to use an existing, disposable PostgreSQL database instead of a container
/// (for machines without Docker); the tests then migrate and write to that database.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _postgres;

    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>The host most tests use. Requests are authenticated as the seeded user by a test scheme; see <see cref="TestAuthHandler"/>.</summary>
    public ApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var external = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(external))
        {
            _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
            await _postgres.StartAsync();
            ConnectionString = _postgres.GetConnectionString();
        }
        else
        {
            ConnectionString = external;
        }

        Factory = new ApiFactory(ConnectionString);

        // Creating the client starts the host, which applies the migrations and seeds the sample documents.
        using var client = Factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }
    }

    /// <summary>A host with the real cookie authentication (no test scheme) on the same database.</summary>
    public RealAuthFactory CreateRealAuthFactory(Action<IWebHostBuilder>? configure = null) =>
        new(ConnectionString, configure);
}

/// <summary>Everything the hosts share. HTTPS base address: the auth cookie is Secure, so a cookie jar only returns it over HTTPS.</summary>
public static class TestHost
{
    public const string Password = "correct-horse-battery-staple";
    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    public static readonly WebApplicationFactoryClientOptions HttpsClient = new()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true,
    };

    public static void Configure(IWebHostBuilder builder, string connectionString)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Auth:Password", Password);
        // Lets a test choose the connection's remote address per request (TestServer has none), which the rate limiter
        // and the forwarded-headers middleware need.
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, RemoteIpStartupFilter>());
    }
}

/// <summary>The standard test host: the real application with the authentication scheme replaced by <see cref="TestAuthHandler"/>.</summary>
public sealed class ApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestHost.Configure(builder, connectionString);
        builder.ConfigureServices(services =>
            services.AddAuthentication(TestAuthHandler.SchemeName).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { }));
    }
}

/// <summary>The application exactly as deployed: cookie authentication, real login, real authorization.</summary>
public sealed class RealAuthFactory(string connectionString, Action<IWebHostBuilder>? configure = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestHost.Configure(builder, connectionString);
        configure?.Invoke(builder);
    }

    /// <summary>A browser-like client: HTTPS, cookies kept, no redirects.</summary>
    public HttpClient CreateBrowser(bool handleCookies = true) =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = TestHost.HttpsClient.BaseAddress,
            AllowAutoRedirect = false,
            HandleCookies = handleCookies,
        });
}

/// <summary>Authenticates every request as the seeded user so the existing endpoint tests keep exercising their own behaviour.</summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, SeededUser.Id.ToString())], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

/// <summary>Sets <c>HttpContext.Connection.RemoteIpAddress</c> from the <c>X-Test-Remote-Ip</c> request header (absent: left unset).</summary>
internal sealed class RemoteIpStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(TestHost.RemoteIpHeader, out var value)
                    && IPAddress.TryParse(value.ToString(), out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                return nextMiddleware();
            });
            next(app);
        };
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}
