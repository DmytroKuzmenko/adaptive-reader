using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AdaptiveReader.Core.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only, so that creating a migration never starts the application (and never seeds).
/// The connection string comes from <c>ConnectionStrings__Default</c> and defaults to the local compose database.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=adaptive_reader;Username=adaptive_reader;Password=adaptive_reader_dev";

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
        return new AppDbContext(options);
    }
}
