using AdaptiveReader.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Core.Reading;

/// <summary>A saved position together with its computed percentage.</summary>
public sealed record ProgressSnapshot(Guid DocumentId, Guid SectionId, Guid SentenceId, int Percent, DateTimeOffset UpdatedAt);

public static class ReadingProgressQueries
{
    /// <summary>Loads the user's progress (optionally only for some documents) with percentages. Read-only.</summary>
    public static async Task<Dictionary<Guid, ProgressSnapshot>> LoadAsync(
        AppDbContext db,
        Guid userId,
        IReadOnlyCollection<Guid>? documentIds,
        CancellationToken ct)
    {
        var query = db.ReadingProgress.AsNoTracking().Where(p => p.UserId == userId);
        if (documentIds is not null)
        {
            query = query.Where(p => documentIds.Contains(p.DocumentId));
        }

        var rows = await query.ToListAsync(ct);
        var result = new Dictionary<Guid, ProgressSnapshot>();
        if (rows.Count == 0)
        {
            return result;
        }

        var progressDocumentIds = rows.Select(p => p.DocumentId).ToList();
        var sentenceIds = rows.Select(p => p.SentenceId).ToList();

        var sections = (await db.Sections
                .AsNoTracking()
                .Where(s => progressDocumentIds.Contains(s.DocumentId))
                .Select(s => new { s.Id, s.DocumentId, s.Order, Count = s.Sentences.Count() })
                .ToListAsync(ct))
            .ToLookup(s => s.DocumentId);

        var sentenceOrders = await db.Sentences
            .AsNoTracking()
            .Where(s => sentenceIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Order })
            .ToDictionaryAsync(s => s.Id, s => s.Order, ct);

        foreach (var row in rows)
        {
            var documentSections = sections[row.DocumentId].ToList();
            var section = documentSections.FirstOrDefault(s => s.Id == row.SectionId);
            var percent = 0;
            if (section is not null && sentenceOrders.TryGetValue(row.SentenceId, out var order))
            {
                var before = documentSections.Where(s => s.Order < section.Order).Sum(s => s.Count);
                percent = ProgressCalculator.Percent(before, order, documentSections.Sum(s => s.Count));
            }

            result[row.DocumentId] = new ProgressSnapshot(
                row.DocumentId, row.SectionId, row.SentenceId, percent, row.UpdatedAt);
        }

        return result;
    }
}
