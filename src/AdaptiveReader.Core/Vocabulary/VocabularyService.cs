using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Core.Vocabulary;

public sealed record SaveVocabularyCommand(
    Guid UserId,
    DocumentLanguage Language,
    string? Headword,
    string? SurfaceForm,
    Guid SentenceId,
    string? Note);

public enum UpdateVocabularyError
{
    ItemNotFound,
    InvalidHeadword,
    HeadwordTaken,
}

public sealed class UpdateVocabularyException(UpdateVocabularyError error, string message, Guid? existingItemId = null) : Exception(message)
{
    public UpdateVocabularyError Error { get; } = error;

    /// <summary>For <see cref="UpdateVocabularyError.HeadwordTaken"/>: the item that already has the headword.</summary>
    public Guid? ExistingItemId { get; } = existingItemId;
}

public enum SaveVocabularyError
{
    InvalidHeadword,
    InvalidSurfaceForm,
    NoteTooLong,
    SentenceNotFound,
    SurfaceFormNotInSentence,
    LanguageMismatch,
}

public sealed record SaveVocabularyResult(VocabularyItem Item, WordEncounter Encounter, int EncounterCount, bool ItemCreated);

public sealed class SaveVocabularyException(SaveVocabularyError error, string message) : Exception(message)
{
    public SaveVocabularyError Error { get; } = error;
}

/// <summary>Saving a word or phrase with the sentence it was met in (MVP_SPEC S10).</summary>
public sealed class VocabularyService(AppDbContext db)
{
    /// <exception cref="SaveVocabularyException">The command violates a rule from S10.</exception>
    public async Task<SaveVocabularyResult> SaveAsync(SaveVocabularyCommand command, CancellationToken ct)
    {
        try
        {
            return await TrySaveAsync(command, ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent save (double tap) created the same item or encounter first; the unique indexes caught it.
            // A second attempt finds that row and reuses it.
            db.ChangeTracker.Clear();
            return await TrySaveAsync(command, ct);
        }
    }

    private async Task<SaveVocabularyResult> TrySaveAsync(SaveVocabularyCommand command, CancellationToken ct)
    {
        var headword = HeadwordNormalizer.Clean(command.Headword);
        if (!HeadwordNormalizer.IsValidHeadword(headword))
        {
            throw new SaveVocabularyException(
                SaveVocabularyError.InvalidHeadword,
                $"The headword must have 1–{HeadwordNormalizer.MaxLength} characters and contain a letter.");
        }

        // The surface form is matched against the sentence exactly as sent; cleaning only checks its length.
        var surfaceForm = command.SurfaceForm ?? string.Empty;
        var cleanedSurface = HeadwordNormalizer.Clean(surfaceForm);
        if (cleanedSurface.Length is < 1 or > HeadwordNormalizer.MaxLength)
        {
            throw new SaveVocabularyException(
                SaveVocabularyError.InvalidSurfaceForm,
                $"The selected text must have 1–{HeadwordNormalizer.MaxLength} characters.");
        }

        var note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim();
        if (note is { Length: > HeadwordNormalizer.MaxNoteLength })
        {
            throw new SaveVocabularyException(
                SaveVocabularyError.NoteTooLong,
                $"The note can have at most {HeadwordNormalizer.MaxNoteLength} characters.");
        }

        var sentence = await db.Sentences
            .Where(s => s.Id == command.SentenceId)
            .Join(db.Sections, s => s.SectionId, section => section.Id, (s, section) => new { Sentence = s, section.DocumentId })
            .Join(db.Documents, x => x.DocumentId, d => d.Id, (x, d) => new
            {
                x.Sentence.Id,
                x.Sentence.Text,
                x.Sentence.SectionId,
                DocumentId = d.Id,
                d.Title,
                d.Language,
                d.UserId,
            })
            .Where(x => x.UserId == command.UserId)
            .SingleOrDefaultAsync(ct)
            ?? throw new SaveVocabularyException(SaveVocabularyError.SentenceNotFound, "Sentence not found.");

        if (!sentence.Text.Contains(surfaceForm.Trim(), StringComparison.Ordinal))
        {
            throw new SaveVocabularyException(
                SaveVocabularyError.SurfaceFormNotInSentence,
                "The selected text does not occur in the sentence.");
        }

        if (sentence.Language != command.Language)
        {
            throw new SaveVocabularyException(
                SaveVocabularyError.LanguageMismatch,
                "The language does not match the document's language.");
        }

        var now = DateTimeOffset.UtcNow;
        var normalized = HeadwordNormalizer.Normalize(headword);
        var item = await db.VocabularyItems.SingleOrDefaultAsync(
            i => i.UserId == command.UserId && i.Language == command.Language && i.NormalizedHeadword == normalized,
            ct);
        var created = item is null;
        if (item is null)
        {
            item = new VocabularyItem
            {
                Id = Guid.CreateVersion7(),
                UserId = command.UserId,
                Language = command.Language,
                Headword = headword,
                NormalizedHeadword = normalized,
                Status = VocabularyStatus.Learning,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.VocabularyItems.Add(item);
        }

        var encounter = created
            ? null
            : await db.WordEncounters.SingleOrDefaultAsync(e => e.VocabularyItemId == item.Id && e.SentenceId == sentence.Id, ct);
        if (encounter is null)
        {
            encounter = new WordEncounter
            {
                Id = Guid.CreateVersion7(),
                VocabularyItemId = item.Id,
                SentenceId = sentence.Id,
                SectionId = sentence.SectionId,
                DocumentId = sentence.DocumentId,
                SurfaceForm = surfaceForm.Trim(),
                SentenceText = sentence.Text,
                DocumentTitle = sentence.Title,
                Note = note,
                CreatedAt = now,
            };
            db.WordEncounters.Add(encounter);
        }
        else if (note is not null)
        {
            // Same item, same sentence: no duplicate, only the note changes (S10).
            encounter.Note = note;
        }

        if (!created && db.Entry(encounter).State != EntityState.Unchanged)
        {
            item.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        var count = await db.WordEncounters.CountAsync(e => e.VocabularyItemId == item.Id, ct);
        return new SaveVocabularyResult(item, encounter, count, created);
    }

    /// <summary>
    /// MVP_SPEC S11: change status and/or headword. A headword that another item of the same language already has is
    /// refused; there is no automatic merge in the MVP.
    /// </summary>
    /// <exception cref="UpdateVocabularyException">The item does not belong to the user, or the change is invalid.</exception>
    public async Task<VocabularyItem> UpdateAsync(Guid userId, Guid itemId, VocabularyStatus? status, string? headword, CancellationToken ct)
    {
        var item = await db.VocabularyItems.SingleOrDefaultAsync(i => i.Id == itemId && i.UserId == userId, ct)
            ?? throw new UpdateVocabularyException(UpdateVocabularyError.ItemNotFound, "Vocabulary item not found.");

        if (headword is not null)
        {
            var cleaned = HeadwordNormalizer.Clean(headword);
            if (!HeadwordNormalizer.IsValidHeadword(cleaned))
            {
                throw new UpdateVocabularyException(
                    UpdateVocabularyError.InvalidHeadword,
                    $"The headword must have 1–{HeadwordNormalizer.MaxLength} characters and contain a letter.");
            }

            var normalized = HeadwordNormalizer.Normalize(cleaned);
            var existing = await db.VocabularyItems
                .Where(i => i.UserId == userId && i.Language == item.Language && i.NormalizedHeadword == normalized && i.Id != item.Id)
                .Select(i => (Guid?)i.Id)
                .FirstOrDefaultAsync(ct);
            if (existing is not null)
            {
                throw new UpdateVocabularyException(
                    UpdateVocabularyError.HeadwordTaken,
                    $"“{cleaned}” is already in your vocabulary. Delete one of the two items or keep both headwords different.",
                    existing);
            }

            // A casing-only change keeps the identity and just changes how it is shown.
            item.Headword = cleaned;
            item.NormalizedHeadword = normalized;
        }

        if (status is not null)
        {
            item.Status = status.Value;
        }

        item.UpdatedAt = DateTimeOffset.UtcNow;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent change took the headword between the check and the save.
            throw new UpdateVocabularyException(UpdateVocabularyError.HeadwordTaken, "The headword is already in your vocabulary.");
        }

        return item;
    }
}