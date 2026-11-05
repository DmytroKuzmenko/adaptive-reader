using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AdaptiveReader.Core.Persistence;

/// <summary>
/// Creates the single user row if it does not exist. Used by <c>--migrate</c> (production) and by the development
/// seed. It never imports documents; sample data is a development-only concern.
/// </summary>
public static class UserInitializer
{
    /// <returns><c>true</c> when the user was created, <c>false</c> when it already existed.</returns>
    public static async Task<bool> EnsureUserAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(u => u.Id == SeededUser.Id, ct))
        {
            return false;
        }

        db.Users.Add(new User
        {
            Id = SeededUser.Id,
            ExplanationLanguage = ExplanationLanguage.Default,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Created the user {UserId}", SeededUser.Id);
        return true;
    }
}
