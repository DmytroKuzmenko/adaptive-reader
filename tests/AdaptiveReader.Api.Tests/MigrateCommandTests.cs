using System.Diagnostics;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Runs the real application binary with <c>--migrate</c> against an empty database, the way the container does on a
/// first install: it must migrate, create the single user, import no sample documents, need no password, and exit.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class MigrateCommandTests(ApiFixture fixture) : IAsyncLifetime
{
    private string _database = string.Empty;
    private string _connectionString = string.Empty;

    public async Task InitializeAsync()
    {
        _database = $"ar_migrate_{Guid.NewGuid():N}";
        var builder = new NpgsqlConnectionStringBuilder(fixture.ConnectionString);
        await using (var admin = new NpgsqlConnection(builder.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        builder.Database = _database;
        _connectionString = builder.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        var builder = new NpgsqlConnectionStringBuilder(fixture.ConnectionString);
        await using var admin = new NpgsqlConnection(builder.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    private (int ExitCode, string Output) RunMigrate(string connectionString, params string[] extraArgs)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "AdaptiveReader.Api.dll");
        var info = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        info.ArgumentList.Add(dll);
        info.ArgumentList.Add("--migrate");
        foreach (var arg in extraArgs)
        {
            info.ArgumentList.Add(arg);
        }

        // A production-like environment: no Development defaults, no password.
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        info.Environment["ConnectionStrings__Default"] = connectionString;
        info.Environment.Remove("Auth__Password");

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(90)), "--migrate did not finish (it must not start the web server).");
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private async Task<AppDbContext> OpenAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connectionString).Options;
        var db = new AppDbContext(options);
        await Task.CompletedTask;
        return db;
    }

    [Fact]
    public async Task Migrate_creates_the_schema_and_the_single_user_without_sample_documents_or_a_password()
    {
        var (exitCode, output) = RunMigrate(_connectionString);

        Assert.True(exitCode == 0, output);
        await using var db = await OpenAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(1, await db.Users.CountAsync());
        var user = await db.Users.SingleAsync();
        Assert.Equal(SeededUser.Id, user.Id);
        Assert.Equal("en", user.ExplanationLanguage);
        Assert.Equal(0, await db.Documents.CountAsync());
    }

    [Fact]
    public async Task Migrate_is_idempotent_and_keeps_existing_data()
    {
        Assert.Equal(0, RunMigrate(_connectionString).ExitCode);
        await using (var db = await OpenAsync())
        {
            var user = await db.Users.SingleAsync();
            user.ExplanationLanguage = "uk";
            db.Documents.Add(Core.Library.DocumentImporter.Import(user.Id, Core.Library.DocumentLanguage.En, "A sentence to keep. Another one."));
            await db.SaveChangesAsync();
        }

        var (exitCode, output) = RunMigrate(_connectionString);

        Assert.True(exitCode == 0, output);
        await using var after = await OpenAsync();
        Assert.Equal("uk", (await after.Users.SingleAsync()).ExplanationLanguage);
        Assert.Equal(1, await after.Documents.CountAsync());
    }

    [Fact]
    public void Migrate_fails_with_a_non_zero_exit_code_when_the_database_is_unreachable()
    {
        var (exitCode, output) = RunMigrate("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("Migration failed", output, StringComparison.Ordinal);
    }
}
