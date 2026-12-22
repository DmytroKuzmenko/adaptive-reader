using System.Text.Json;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Speech;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Core.Vocabulary;
using Microsoft.EntityFrameworkCore;

namespace AdaptiveReader.Api.Demo;

public sealed record DemoWarmupItem(string Language, string Sentence, string Kind, string? Selection, string? Headword);

public sealed record DemoWarmupPlan(string ExplanationLanguage, IReadOnlyList<DemoWarmupItem> Items)
{
    public static DemoWarmupPlan Load(string path) =>
        JsonSerializer.Deserialize<DemoWarmupPlan>(File.ReadAllText(path), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException($"{path} is empty.");
}

/// <summary>
/// <c>--demo-warmup</c> (MVP_SPEC S17): run once, with real providers and <c>Demo:Enabled=false</c>, against the demo
/// database. It migrates, seeds the sample documents, saves the planned selections as vocabulary (so the demo
/// underlines them), and stores their explanations and audio, plus audio for each planned sentence. Repeating it
/// costs nothing for rows that already exist.
/// </summary>
public static class DemoWarmup
{
    public static async Task<int> RunAsync(IServiceProvider services, string samplesDirectory, ILogger logger, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();
        await DevelopmentSeeder.MigrateAndSeedAsync(db, samplesDirectory, logger, ct);

        var plan = DemoWarmupPlan.Load(Path.Combine(samplesDirectory, "demo-warmup.json"));
        var owner = await db.Users.SingleAsync(u => u.Id == SeededUser.Id, ct);
        owner.ExplanationLanguage = plan.ExplanationLanguage;
        await db.SaveChangesAsync(ct);

        var vocabulary = provider.GetRequiredService<VocabularyService>();
        var explanations = provider.GetRequiredService<ExplanationService>();
        var speech = provider.GetRequiredService<SpeechService>();
        var failures = 0;
        foreach (var item in plan.Items)
        {
            var language = DocumentLanguageExtensions.FromCode(item.Language);
            var sentenceId = await FindSentenceAsync(db, language, item.Sentence, ct);
            if (sentenceId is null)
            {
                logger.LogError("Demo warm-up: sentence not found in the samples: {Sentence}", item.Sentence);
                failures++;
                continue;
            }

            var kind = Enum.Parse<ExplanationKind>(item.Kind, ignoreCase: true);
            var selection = kind == ExplanationKind.Sentence ? item.Sentence : item.Selection!;
            try
            {
                if (kind != ExplanationKind.Sentence)
                {
                    await vocabulary.SaveAsync(new SaveVocabularyCommand(SeededUser.Id, language, item.Headword ?? selection, selection, sentenceId.Value, null), ct);
                    await speech.GetOrCreateAsync(SeededUser.Id, language, selection, ct);
                }

                await speech.GetOrCreateAsync(SeededUser.Id, language, item.Sentence, ct);
                var prepared = await explanations.PrepareAsync(SeededUser.Id, sentenceId.Value, selection, kind, regenerate: false, ct);
                var done = await explanations.ExplainAsync(prepared, ct);
                logger.LogInformation("Demo warm-up: {Selection} ({Kind}) {Source}", selection, kind, done.Cached ? "already stored" : "generated");
            }
            catch (Exception ex) when (ex is ExplanationProviderException or SpeechProviderException or SaveVocabularyException)
            {
                logger.LogError(ex, "Demo warm-up failed for {Selection}", selection);
                failures++;
            }
        }

        logger.LogInformation("Demo warm-up finished: {Count} items, {Failures} failures", plan.Items.Count, failures);
        return failures == 0 ? 0 : 1;
    }

    private static Task<Guid?> FindSentenceAsync(AppDbContext db, DocumentLanguage language, string text, CancellationToken ct) =>
        db.Sentences
            .Where(s => s.Text == text)
            .Join(db.Sections, s => s.SectionId, section => section.Id, (s, section) => new { s.Id, section.DocumentId })
            .Join(db.Documents.Where(d => d.UserId == SeededUser.Id && d.Language == language), x => x.DocumentId, d => d.Id, (x, _) => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
}
