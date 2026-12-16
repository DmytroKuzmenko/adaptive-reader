using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Reading;
using AdaptiveReader.Core.Speech;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Core.Vocabulary;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Core.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Section> Sections => Set<Section>();

    public DbSet<Sentence> Sentences => Set<Sentence>();

    public DbSet<ReadingProgress> ReadingProgress => Set<ReadingProgress>();

    public DbSet<VocabularyItem> VocabularyItems => Set<VocabularyItem>();

    public DbSet<WordEncounter> WordEncounters => Set<WordEncounter>();

    public DbSet<GeneratedExplanation> GeneratedExplanations => Set<GeneratedExplanation>();

    public DbSet<AiCacheHit> AiCacheHits => Set<AiCacheHit>();

    public DbSet<AudioClip> AudioClips => Set<AudioClip>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}
