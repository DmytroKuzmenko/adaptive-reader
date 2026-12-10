using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AdaptiveReader.Core.Persistence;

/// <summary>What the <c>--migrate</c> switch does in production: apply migrations and make sure the owner row exists.</summary>
public static class DatabaseMigrator
{
    public static async Task MigrateAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        await db.Database.MigrateAsync(ct);
        logger.LogInformation("Database migrations applied");
        await EnsureOwnerAsync(db, logger, ct);
    }

    /// <summary>
    /// Creates the single owner user (<see cref="SeededUser.Id"/>) when it is missing. The login endpoint signs in
    /// as this user, so every deployment needs the row before the first document is imported.
    /// </summary>
    public static async Task EnsureOwnerAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(u => u.Id == SeededUser.Id, ct))
        {
            return;
        }

        db.Users.Add(new User
        {
            Id = SeededUser.Id,
            ExplanationLanguage = "en",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Created the owner user {UserId}", SeededUser.Id);
    }
}
