using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S16 and DECISIONS D16: stored cost, usage aggregation, telemetry spans.</summary>
[Collection(ApiCollection.Name)]
public sealed class AiUsageTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _documents = [];
    private readonly List<Guid> _users = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Documents.Where(d => _documents.Contains(d.Id)).ExecuteDeleteAsync();
        await db.Users.Where(u => _users.Contains(u.Id)).ExecuteDeleteAsync();
    }

    /// <summary>A separate user, so the numbers are not mixed with other tests' explanations.</summary>
    private async Task<(HttpClient Client, Guid UserId)> NewUserAsync()
    {
        var id = Guid.CreateVersion7();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = id, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        _users.Add(id);
        var factory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddScoped<ICurrentUser>(_ => new FixedUser(id))));
        return (fixture.CreateClient(factory), id);
    }

    private async Task<SectionResponse> ImportAsync(HttpClient client)
    {
        var created = await client.PostAsJsonAsync("/api/documents", new { language = "de", text = $"Der Hund {Guid.NewGuid():N} schlief. Es regnete." });
        var id = (await created.Content.ReadFromJsonAsync<CreatedDocumentResponse>())!.Id;
        _documents.Add(id);
        var document = (await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{id}"))!;
        return (await client.GetFromJsonAsync<SectionResponse>($"/api/documents/{id}/sections/{document.Sections[0].Id}"))!;
    }

    [Fact]
    public async Task A_generated_explanation_stores_its_estimated_cost()
    {
        var (client, _) = await NewUserAsync();
        var section = await ImportAsync(client);

        var explanation = (await (await client.PostAsJsonAsync("/api/explanations", new { sentenceId = section.Sentences[0].Id, selectedText = "Hund", kind = "word" }))
            .Content.ReadFromJsonAsync<ExplanationResponse>())!;

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().GeneratedExplanations.SingleAsync(e => e.Id == explanation.Id);
        var expected = ((row.InputTokens!.Value * 1m) + (row.OutputTokens!.Value * 2m)) / 1_000_000m;
        Assert.Equal(Math.Round(expected, 6), row.EstimatedCostUsd);
    }

    [Fact]
    public async Task Usage_counts_calls_and_cache_hits_from_requests_for_the_current_user_only()
    {
        var (client, _) = await NewUserAsync();
        var (other, _) = await NewUserAsync();
        var section = await ImportAsync(client);
        var otherSection = await ImportAsync(other);
        var body = new { sentenceId = section.Sentences[0].Id, selectedText = "Hund", kind = "word" };

        await client.PostAsJsonAsync("/api/explanations", body);
        await client.PostAsJsonAsync("/api/explanations", body); // cached
        await client.PostAsJsonAsync("/api/explanations/stream", body); // cached, through the stream
        await client.PostAsJsonAsync("/api/explanations", new { sentenceId = section.Sentences[0].Id, selectedText = "Hund", kind = "word", regenerate = true });
        await other.PostAsJsonAsync("/api/explanations", new { sentenceId = otherSection.Sentences[0].Id, selectedText = "Hund", kind = "word" });

        var usage = (await client.GetFromJsonAsync<AiUsageResponse>("/api/me/ai-usage"))!;

        var item = Assert.Single(usage.Items);
        Assert.Equal(("explanations", "fake-explainer", 2, 2), (item.Feature, item.Model, item.ProviderCalls, item.CacheHits));
        Assert.True(item.InputTokens > 0 && item.OutputTokens > 0);
        Assert.True(usage.CostComplete);
        Assert.Equal(item.EstimatedCostUsd, usage.EstimatedCostUsd);
        Assert.NotNull(item.LatencyP50Ms);
        Assert.Equal(DateTimeOffset.UtcNow.ToString("yyyy-MM"), usage.Month);
    }

    [Fact]
    public async Task Usage_aggregates_seeded_rows_by_month_and_model_and_flags_unpriced_models()
    {
        var (client, userId) = await NewUserAsync();
        var section = await ImportAsync(client);
        var sentenceId = section.Sentences[0].Id;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            GeneratedExplanation Row(string model, int latency, decimal? cost, DateTimeOffset at) => new()
            {
                Id = Guid.CreateVersion7(), UserId = userId, CacheKey = Guid.NewGuid().ToString("N"), SentenceId = sentenceId,
                Kind = ExplanationKind.Word, TargetLanguage = DocumentLanguage.De, ExplanationLanguage = "ru", SelectedText = "Hund",
                ContextText = "x", Result = "{}", Provider = "openai", Model = model, PromptVersion = "v1",
                InputTokens = 100, OutputTokens = 50, LatencyMs = latency, EstimatedCostUsd = cost, CreatedAt = at,
            };
            var march = new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
            db.GeneratedExplanations.AddRange(
                Row("priced", 100, 0.001m, march),
                Row("priced", 300, 0.002m, march.AddDays(5)),
                Row("priced", 200, 0.003m, march.AddMonths(1)), // April: not counted
                Row("unpriced", 900, null, march));
            db.AiCacheHits.Add(new AiCacheHit { Id = Guid.CreateVersion7(), UserId = userId, Feature = "explanations", Model = "priced", OccurredAt = march });
            await db.SaveChangesAsync();
        }

        var usage = (await client.GetFromJsonAsync<AiUsageResponse>("/api/me/ai-usage?month=2026-03"))!;

        Assert.Equal("2026-03", usage.Month);
        var priced = usage.Items.Single(i => i.Model == "priced");
        Assert.Equal((2, 1, 200L, 100L, 0.003m, 100, 300), (priced.ProviderCalls, priced.CacheHits, priced.InputTokens, priced.OutputTokens, priced.EstimatedCostUsd, priced.LatencyP50Ms, priced.LatencyP95Ms));
        var unpriced = usage.Items.Single(i => i.Model == "unpriced");
        Assert.Null(unpriced.EstimatedCostUsd);
        Assert.False(usage.CostComplete);
        Assert.Equal(0.003m, usage.EstimatedCostUsd);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("march")]
    [InlineData("2026-3")]
    public async Task An_invalid_month_is_400(string month)
    {
        var response = await fixture.CreateClient().GetAsync($"/api/me/ai-usage?month={month}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(ErrorCodes.InvalidMonth, json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Each_explanation_request_is_a_span_with_cache_and_token_tags()
    {
        var (client, _) = await NewUserAsync();
        var section = await ImportAsync(client);
        var body = new { sentenceId = section.Sentences[0].Id, selectedText = "Hund", kind = "word" };
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AiTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => { lock (spans) { spans.Add(activity); } },
        };
        ActivitySource.AddActivityListener(listener);

        await client.PostAsJsonAsync("/api/explanations", body);
        await client.PostAsJsonAsync("/api/explanations", body);

        var mine = spans.Where(s => s.OperationName == "explanation" && (string?)s.GetTagItem("adaptive_reader.explanation.kind") == "word").TakeLast(2).ToList();
        Assert.Equal([false, true], mine.Select(s => (bool)s.GetTagItem("adaptive_reader.cache_hit")!));
        Assert.Equal("fake-explainer", mine[0].GetTagItem("gen_ai.request.model"));
        Assert.NotNull(mine[0].GetTagItem("gen_ai.usage.input_tokens"));
    }

    [Fact]
    public async Task A_cost_reported_by_the_provider_wins_over_the_price_table()
    {
        var (client, _) = await NewUserAsync();
        var section = await ImportAsync(client);
        var reporting = fixture.CreateClient(fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddScoped<ICurrentUser>(_ => new FixedUser(_users[0]));
            s.AddSingleton<IExplanationProvider, CostReportingProvider>();
        })));

        var explanation = (await (await reporting.PostAsJsonAsync("/api/explanations", new { sentenceId = section.Sentences[0].Id, selectedText = "Hund", kind = "word" }))
            .Content.ReadFromJsonAsync<ExplanationResponse>())!;

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().GeneratedExplanations.SingleAsync(e => e.Id == explanation.Id);
        Assert.Equal(0.0042m, row.EstimatedCostUsd);
    }

    /// <summary>Answers like the fake, but with a provider-reported cost, as OpenRouter does.</summary>
    private sealed class CostReportingProvider : IExplanationProvider
    {
        private readonly FakeExplanationProvider _fake = new();

        public async IAsyncEnumerable<ExplanationStreamItem> StreamAsync(ExplanationRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await foreach (var item in _fake.StreamAsync(request, ct))
            {
                yield return item is ExplanationStreamItem.Completed completed
                    ? new ExplanationStreamItem.Completed(completed.Result with { CostUsd = 0.0042m })
                    : item;
            }
        }
    }

    private sealed class FixedUser(Guid id) : ICurrentUser
    {
        public Guid Id => id;
    }
}
