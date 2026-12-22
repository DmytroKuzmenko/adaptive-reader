using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Production configuration checks that need no database: startup fails without a password (MVP_SPEC S14), and a
/// started host rejects anonymous API calls. Production never migrates at startup, so the unreachable connection
/// string is not touched.
/// </summary>
public class ProductionStartupTests
{
    private const string UnusedDatabase = "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused";

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Host_refuses_to_start_without_a_password(string environment)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:Default", UnusedDatabase);
        });

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(Messages(exception), m => m.Contains("Auth:Password", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Host_with_a_password_starts_and_requires_authentication()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", UnusedDatabase);
            builder.UseSetting("Auth:Password", "production-password");
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/documents");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("OpenRouter", null, "deepseek/deepseek-v4.1-flash-1214", "ApiKey is required for OpenRouter")]
    [InlineData("OpenRouter", "key", null, "Model is required")]
    [InlineData("Ollama", "key", "m", "Type must be Fake, OpenRouter, or OpenAI")]
    public void Host_refuses_to_start_with_an_incomplete_explanation_provider(string type, string? key, string? model, string message)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", UnusedDatabase);
            builder.UseSetting("Auth:Password", "production-password");
            builder.UseSetting("Providers:Explanation:Type", type);
            builder.UseSetting("Providers:Explanation:ApiKey", key);
            builder.UseSetting("Providers:Explanation:Model", model);
        });

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.Contains(Messages(exception), m => m.Contains(message, StringComparison.Ordinal));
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
