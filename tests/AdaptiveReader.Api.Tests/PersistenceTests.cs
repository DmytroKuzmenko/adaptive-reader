using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace AdaptiveReader.Api.Tests;

/// <summary>Proves the migration, the constraints, and the seed against a real PostgreSQL.</summary>
[Collection(ApiCollection.Name)]
public sealed class PersistenceTests(ApiFixture fixture)
{
    private AsyncServiceScope CreateScope() => fixture.Factory.Services.CreateAsyncScope();

    private static async Task<User> AddUserAsync(AppDbContext db)
    {
        var user = new User { Id = Guid.CreateVersion7(), ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task Initial_migration_is_applied_and_matches_the_model()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Contains("20261104000000_InitialCreate", await db.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges(), "The migrations and the model snapshot are out of sync with the entity model.");
    }

    [Fact]
    public async Task Schema_contains_the_tables_and_unique_indexes_from_the_architecture()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var tables = await db.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
            .ToListAsync();
        var uniqueIndexes = await db.Database
            .SqlQuery<string>($"SELECT indexname AS \"Value\" FROM pg_indexes WHERE schemaname = 'public' AND indexdef LIKE 'CREATE UNIQUE INDEX%'")
            .ToListAsync();

        foreach (var table in new[] { "users", "documents", "sections", "sentences" })
        {
            Assert.Contains(table, tables);
        }

        Assert.Contains("IX_documents_UserId_ContentHash", uniqueIndexes);
        Assert.Contains("IX_sections_DocumentId_Order", uniqueIndexes);
        Assert.Contains("IX_sentences_SectionId_Order", uniqueIndexes);
    }

    [Fact]
    public async Task Imported_document_round_trips_through_the_database()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await AddUserAsync(db);
        var imported = DocumentImporter.Import(
            user.Id,
            DocumentLanguage.De,
            "# Eins\nDr. Müller kam. Er blieb.\n\nKapitel 2\nEnde.");
        db.Documents.Add(imported);
        await db.SaveChangesAsync();

        await using var readScope = CreateScope();
        var readDb = readScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var loaded = await readDb.Documents
            .Include(d => d.Sections.OrderBy(s => s.Order))
            .ThenInclude(s => s.Sentences.OrderBy(x => x.Order))
            .SingleAsync(d => d.Id == imported.Id);

        Assert.Equal(DocumentLanguage.De, loaded.Language);
        Assert.Equal(imported.ContentHash, loaded.ContentHash);
        Assert.Equal(imported.NormalizedText, loaded.NormalizedText);
        Assert.Equal(imported.WordCount, loaded.WordCount);
        Assert.Equal(new[] { "Eins", "Kapitel 2" }, loaded.Sections.Select(s => s.Title));
        Assert.Equal(
            new[] { "Dr. Müller kam.", "Er blieb.", "Ende." },
            loaded.Sections.SelectMany(s => s.Sentences).Select(s => s.Text));
    }

    [Fact]
    public async Task Same_text_twice_for_one_user_violates_the_unique_content_hash()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await AddUserAsync(db);
        db.Documents.Add(DocumentImporter.Import(user.Id, DocumentLanguage.En, "Same text."));
        await db.SaveChangesAsync();

        db.Documents.Add(DocumentImporter.Import(user.Id, DocumentLanguage.En, "Same text.", "Different title"));
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgres.SqlState);
        Assert.Equal("IX_documents_UserId_ContentHash", postgres.ConstraintName);
    }

    [Fact]
    public async Task Same_text_is_allowed_for_another_user_and_in_another_language()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var first = await AddUserAsync(db);
        var second = await AddUserAsync(db);

        db.Documents.Add(DocumentImporter.Import(first.Id, DocumentLanguage.En, "Gut."));
        db.Documents.Add(DocumentImporter.Import(first.Id, DocumentLanguage.De, "Gut."));
        db.Documents.Add(DocumentImporter.Import(second.Id, DocumentLanguage.En, "Gut."));

        await db.SaveChangesAsync();

        Assert.Equal(2, await db.Documents.CountAsync(d => d.UserId == first.Id));
        Assert.Equal(1, await db.Documents.CountAsync(d => d.UserId == second.Id));
    }

    [Fact]
    public async Task Deleting_a_document_cascades_to_sections_and_sentences_in_the_database()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await AddUserAsync(db);
        var imported = DocumentImporter.Import(user.Id, DocumentLanguage.En, "# A\nOne. Two.\n\n# B\nThree.");
        db.Documents.Add(imported);
        await db.SaveChangesAsync();
        var sectionIds = imported.Sections.Select(s => s.Id).ToList();

        // ExecuteDelete bypasses EF's own cascade handling, so only the foreign keys can remove the children.
        await db.Documents.Where(d => d.Id == imported.Id).ExecuteDeleteAsync();

        Assert.False(await db.Sections.AnyAsync(s => sectionIds.Contains(s.Id)));
        Assert.False(await db.Sentences.AnyAsync(s => sectionIds.Contains(s.SectionId)));
    }

    [Fact]
    public async Task Deleting_a_user_cascades_to_their_documents()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await AddUserAsync(db);
        var imported = DocumentImporter.Import(user.Id, DocumentLanguage.En, "Some text.");
        db.Documents.Add(imported);
        await db.SaveChangesAsync();

        await db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync();

        Assert.False(await db.Documents.AnyAsync(d => d.Id == imported.Id));
    }

    [Fact]
    public async Task Language_check_constraint_rejects_unsupported_languages()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await AddUserAsync(db);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO documents ("Id", "UserId", "Title", "Language", "NormalizedText", "ContentHash", "WordCount", "CreatedAt")
            VALUES ({Guid.CreateVersion7()}, {user.Id}, 'T', 'fr', 'Texte.', {new string('0', 64)}, 1, {DateTimeOffset.UtcNow})
            """));

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Equal("CK_documents_language", exception.ConstraintName);
    }

    [Fact]
    public async Task Section_order_is_unique_within_a_document()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await AddUserAsync(db);
        var imported = DocumentImporter.Import(user.Id, DocumentLanguage.En, "Only section.");
        db.Documents.Add(imported);
        await db.SaveChangesAsync();

        db.Sections.Add(new Section { Id = Guid.CreateVersion7(), DocumentId = imported.Id, Order = 0, Title = "Duplicate order" });
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    [Fact]
    public async Task Seeding_is_idempotent()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = await db.Documents.CountAsync(d => d.UserId == SeededUser.Id);

        await DevelopmentSeeder.MigrateAndSeedAsync(db, Path.Combine(AppContext.BaseDirectory, "samples"), NullLogger.Instance);

        Assert.Equal(2, before);
        Assert.Equal(before, await db.Documents.CountAsync(d => d.UserId == SeededUser.Id));
        Assert.Equal(1, await db.Users.CountAsync(u => u.Id == SeededUser.Id));
    }

    [Fact]
    public async Task Seeded_samples_are_copied_next_to_the_binaries_and_cover_both_languages()
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var languages = await db.Documents
            .Where(d => d.UserId == SeededUser.Id)
            .Select(d => d.Language)
            .ToListAsync();

        Assert.Equal(2, languages.Count);
        Assert.Contains(DocumentLanguage.De, languages);
        Assert.Contains(DocumentLanguage.En, languages);
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "samples", "de", "der-kleine-hafen.md")));
    }
}
