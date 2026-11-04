using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Until authentication exists (Slice 5) the host must refuse to start outside Development and Testing,
/// otherwise every request would silently act as the seeded user. These tests need no database or Docker:
/// the guard throws before the database is touched.
/// </summary>
public class ProductionStartupTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Host_refuses_to_start_outside_development_and_testing(string environment)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused");
        });

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        var messages = Messages(exception).ToList();
        Assert.Contains(messages, m => m.Contains("SeededCurrentUser", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains($"'{environment}'", StringComparison.Ordinal));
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
