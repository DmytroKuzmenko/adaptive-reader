using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Reading;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Core.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Section> Sections => Set<Section>();

    public DbSet<Sentence> Sentences => Set<Sentence>();

    public DbSet<ReadingProgress> ReadingProgress => Set<ReadingProgress>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}
