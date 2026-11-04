using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AdaptiveReader.Core.Persistence;

/// <summary>
/// Creates the seeded user and imports the sample texts when the database has no documents yet.
/// Samples live in <c>samples/de</c> and <c>samples/en</c>; the language comes from the folder, the title from the text.
/// </summary>
public static class DevelopmentSeeder
{
    public static async Task MigrateAndSeedAsync(
        AppDbContext db,
        string samplesDirectory,
        ILogger logger,
        CancellationToken ct = default)
    {
        await db.Database.MigrateAsync(ct);
        await SeedAsync(db, samplesDirectory, logger, ct);
    }

    public static async Task SeedAsync(
        AppDbContext db,
        string samplesDirectory,
        ILogger logger,
        CancellationToken ct = default)
    {
        if (!await db.Users.AnyAsync(u => u.Id == SeededUser.Id, ct))
        {
            db.Users.Add(new User
            {
                Id = SeededUser.Id,
                ExplanationLanguage = "en",
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded the default user {UserId}", SeededUser.Id);
        }

        if (await db.Documents.AnyAsync(ct))
        {
            return;
        }

        if (!Directory.Exists(samplesDirectory))
        {
            logger.LogWarning("Sample directory {Directory} not found; no sample documents were seeded", samplesDirectory);
            return;
        }

        var imported = 0;
        foreach (var language in new[] { DocumentLanguage.De, DocumentLanguage.En })
        {
            var directory = Path.Combine(samplesDirectory, language.ToCode());
            if (!Directory.Exists(directory))
            {
                continue;
            }

            var files = Directory.GetFiles(directory, "*.md");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var file in files)
            {
                var text = await File.ReadAllTextAsync(file, ct);
                var document = DocumentImporter.Import(SeededUser.Id, language, text);
                db.Documents.Add(document);
                imported++;
                logger.LogInformation(
                    "Seeded sample document {Title} ({Language}, {Sections} sections)",
                    document.Title,
                    language.ToCode(),
                    document.Sections.Count);
            }
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Seeded {Count} sample documents", imported);
    }
}
