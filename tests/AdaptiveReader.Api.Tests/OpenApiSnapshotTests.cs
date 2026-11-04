using System.Text.Json;
using System.Text.Json.Nodes;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Keeps the committed OpenAPI document (source of the frontend types) in step with the API.
/// Refresh it with <c>UPDATE_OPENAPI=1 dotnet test tests/AdaptiveReader.Api.Tests --filter OpenApiSnapshotTests</c>,
/// then run <c>npm run api:types</c> in <c>web/</c>.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OpenApiSnapshotTests(ApiFixture fixture)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Fact]
    public async Task Committed_openapi_document_is_up_to_date()
    {
        using var client = fixture.Factory.CreateClient();
        var raw = await client.GetStringAsync("/openapi/v1.json");
        var actual = JsonNode.Parse(raw)!.ToJsonString(Indented).ReplaceLineEndings("\n") + "\n";

        var path = Path.Combine(FindRepositoryRoot(), "web", "openapi", "v1.json");
        if (Environment.GetEnvironmentVariable("UPDATE_OPENAPI") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, actual);
            return;
        }

        var expected = File.Exists(path) ? (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n") : string.Empty;
        if (expected != actual)
        {
            // Git-ignored; CI prints `diff` against the committed file.
            await File.WriteAllTextAsync(Path.ChangeExtension(path, ".actual.json"), actual);
        }

        Assert.True(
            expected == actual,
            "web/openapi/v1.json is stale. Regenerate it (see the class comment); the new document was written to web/openapi/v1.actual.json.");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AdaptiveReader.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
