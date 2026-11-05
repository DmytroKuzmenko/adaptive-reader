using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// The host must fail closed: outside Development it refuses to start without a usable password. These tests need no
/// database or Docker: the options are validated before the application serves anything, and a valid configuration
/// starts even though the database address is unreachable (the pending-migration check only logs).
/// </summary>
public class ProductionStartupTests
{
    private const string Unreachable = "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused;Timeout=1";

    private static WebApplicationFactory<Program> Host(string environment, string? password)
    {
        // Environment variables would otherwise leak a real password into the test.
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:Default", Unreachable);
            builder.UseSetting("Auth:Password", password);
        });
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Host_refuses_to_start_outside_development_without_a_password(string environment)
    {
        using var factory = Host(environment, password: null);

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(Messages(exception), m => m.Contains("Auth:Password is not configured", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_password_is_treated_as_missing(string password)
    {
        using var factory = Host("Production", password);

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.Contains(Messages(exception), m => m.Contains("Auth:Password is not configured", StringComparison.Ordinal));
    }

    [Fact]
    public void A_short_password_is_refused_in_production()
    {
        using var factory = Host("Production", "short");

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.Contains(Messages(exception), m => m.Contains("at least 12 characters", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("CHANGE_ME_to-a-long-random-password")]
    [InlineData("please-change-me-now-1234")]
    public void The_placeholder_from_the_example_file_is_refused_in_production(string password)
    {
        using var factory = Host("Production", password);

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.Contains(Messages(exception), m => m.Contains("placeholder", StringComparison.Ordinal));
    }

    [Fact]
    public void A_strong_password_lets_a_production_host_start()
    {
        using var factory = Host("Production", TestHost.Password);

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Fact]
    public void Development_also_requires_a_password_but_has_a_local_default()
    {
        // appsettings.Development.json supplies the local default; clearing it must stop the host.
        using var withDefault = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Default", Unreachable);
            builder.UseSetting("Auth:Password", "");
        });

        var exception = Record.Exception(() => withDefault.CreateClient());

        Assert.Contains(Messages(exception), m => m.Contains("Auth:Password is not configured", StringComparison.Ordinal));
    }

    [Fact]
    public void The_development_database_password_is_refused_in_production()
    {
        using var factory = Host("Production", TestHost.Password).WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Default", "Host=postgres;Database=adaptive_reader;Username=adaptive_reader;Password=adaptive_reader_dev"));

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.Contains(Messages(exception), m => m.Contains("development database password", StringComparison.Ordinal));
    }

    [Fact]
    public void An_invalid_trusted_proxy_setting_stops_the_host()
    {
        using var factory = Host("Production", TestHost.Password).WithWebHostBuilder(builder =>
            builder.UseSetting("ForwardedHeaders:KnownProxies:0", "not-an-ip"));

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.Contains(Messages(exception), m => m.Contains("ForwardedHeaders:KnownProxies", StringComparison.Ordinal));
    }

    private static IEnumerable<string> Messages(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            yield return current.Message;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Messages))
                {
                    yield return inner;
                }
            }
        }
    }
}
