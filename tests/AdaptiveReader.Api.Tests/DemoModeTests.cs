using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Demo;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Speech;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Core.Vocabulary;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S17: the public demo is read-only and can never call a provider.</summary>
[Collection(ApiCollection.Name)]
public sealed class DemoModeTests(ApiFixture fixture)
{
    private WebApplicationFactory<Program> Demo(int requestsPerMinute = 1000) => fixture.Factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("Demo:Enabled", "true");
        b.UseSetting("Demo:RepositoryUrl", "https://example.test/adaptive-reader");
        b.UseSetting("Demo:RequestsPerMinute", requestsPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
    });

    private static async Task<HttpClient> EnterAsync(WebApplicationFactory<Program> factory)
    {
        var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var response = await anonymous.PostAsync("/api/auth/demo", content: null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", ApiFixture.AuthCookieFrom(response));
        return client;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    private async Task<(DocumentResponse Document, SectionResponse Section)> SeededGermanAsync()
    {
        var client = fixture.CreateClient();
        var summary = (await client.GetFromJsonAsync<List<DocumentSummaryResponse>>("/api/documents"))!.First(d => d.Title == "Der kleine Hafen");
        var document = (await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{summary.Id}"))!;
        var section = (await client.GetFromJsonAsync<SectionResponse>($"/api/documents/{summary.Id}/sections/{document.Sections[0].Id}"))!;
        return (document, section);
    }

    [Fact]
    public async Task The_login_page_can_ask_whether_this_is_the_demo()
    {
        var demo = await Demo().CreateClient().GetFromJsonAsync<DemoInfoResponse>("/api/demo");
        var normal = await fixture.CreateAnonymousClient().GetFromJsonAsync<DemoInfoResponse>("/api/demo");

        Assert.Equal(new DemoInfoResponse(true, "https://example.test/adaptive-reader"), demo);
        Assert.Equal(new DemoInfoResponse(false, null), normal);
    }

    [Fact]
    public async Task A_visitor_enters_without_a_password_and_can_read()
    {
        var client = await EnterAsync(Demo());

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/documents")).StatusCode);
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/me"))!;
        Assert.True(me.Features.Explanations && me.Features.Speech);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.CreateAnonymousClient().PostAsync("/api/auth/demo", null)).StatusCode);
    }

    [Fact]
    public async Task Every_write_is_refused_with_demo_read_only()
    {
        var (document, section) = await SeededGermanAsync();
        var client = await EnterAsync(Demo());
        var id = Guid.NewGuid();
        var writes = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Post, "/api/documents", new { language = "de", text = "Ein Satz." }),
            (HttpMethod.Post, "/api/documents/epub", new { }),
            (HttpMethod.Patch, $"/api/documents/{document.Id}", new { title = "x" }),
            (HttpMethod.Delete, $"/api/documents/{document.Id}", null),
            (HttpMethod.Put, $"/api/documents/{document.Id}/progress", new { sectionId = section.Id, sentenceId = section.Sentences[0].Id }),
            (HttpMethod.Post, "/api/vocabulary", new { language = "de", headword = "Hafen", surfaceForm = "Hafen", sentenceId = section.Sentences[0].Id }),
            (HttpMethod.Patch, $"/api/vocabulary/{id}", new { status = "Known" }),
            (HttpMethod.Delete, $"/api/vocabulary/{id}", null),
            (HttpMethod.Patch, $"/api/vocabulary/{id}/encounters/{id}", new { note = "x" }),
            (HttpMethod.Delete, $"/api/vocabulary/{id}/encounters/{id}", null),
            (HttpMethod.Put, "/api/me/settings", new { explanationLanguage = "ru" }),
        };

        foreach (var (method, url, body) in writes)
        {
            using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
            await AssertProblemAsync(await client.SendAsync(request), HttpStatusCode.Forbidden, ErrorCodes.DemoReadOnly);
        }

        Assert.Equal("Der kleine Hafen", (await client.GetFromJsonAsync<DocumentResponse>($"/api/documents/{document.Id}"))!.Title);
    }

    [Fact]
    public async Task Stored_explanations_and_audio_are_served_and_a_miss_is_503_without_a_provider_call()
    {
        var (_, section) = await SeededGermanAsync();
        var sentence = section.Sentences[0];
        var word = sentence.Text.Split(' ')[1];
        var owner = fixture.CreateClient();
        var stored = (await (await owner.PostAsJsonAsync("/api/explanations", new { sentenceId = sentence.Id, selectedText = word, kind = "word" }))
            .Content.ReadFromJsonAsync<ExplanationResponse>())!;
        var clip = (await (await owner.PostAsJsonAsync("/api/speech/clips", new { language = "de", text = word })).Content.ReadFromJsonAsync<ClipResponse>())!;
        var fake = fixture.Factory.Services.GetRequiredService<FakeExplanationProvider>();
        var fakeSpeech = fixture.Factory.Services.GetRequiredService<FakeTextToSpeechProvider>();
        var (calls, speechCalls) = (fake.Calls, fakeSpeech.Calls);
        var client = await EnterAsync(Demo());

        var served = (await (await client.PostAsJsonAsync("/api/explanations", new { sentenceId = sentence.Id, selectedText = word, kind = "word" }))
            .Content.ReadFromJsonAsync<ExplanationResponse>())!;
        var servedClip = (await (await client.PostAsJsonAsync("/api/speech/clips", new { language = "de", text = word })).Content.ReadFromJsonAsync<ClipResponse>())!;

        Assert.True(served.Cached);
        Assert.Equal(stored.Id, served.Id);
        Assert.Equal((clip.Id, true), (servedClip.Id, servedClip.Cached));
        await AssertProblemAsync(await client.PostAsJsonAsync("/api/explanations", new { sentenceId = sentence.Id, selectedText = sentence.Text, kind = "sentence" }), HttpStatusCode.ServiceUnavailable, ErrorCodes.ExplanationUnavailable);
        await AssertProblemAsync(await client.PostAsJsonAsync("/api/explanations", new { sentenceId = sentence.Id, selectedText = word, kind = "word", regenerate = true }), HttpStatusCode.ServiceUnavailable, ErrorCodes.ExplanationUnavailable);
        await AssertProblemAsync(await client.PostAsJsonAsync("/api/speech/clips", new { language = "de", text = $"Nie gehört {Guid.NewGuid():N}" }), HttpStatusCode.ServiceUnavailable, ErrorCodes.SpeechUnavailable);
        Assert.Equal((calls, speechCalls), (fake.Calls, fakeSpeech.Calls));
    }

    [Fact]
    public async Task Cache_hits_are_recorded_for_the_owner_but_not_for_demo_visitors()
    {
        var (_, section) = await SeededGermanAsync();
        var sentence = section.Sentences[0];
        var explanation = new { sentenceId = sentence.Id, selectedText = sentence.Text.Split(' ')[1], kind = "word" };
        var speech = new { language = "de", text = explanation.selectedText };
        var owner = fixture.CreateClient();
        (await owner.PostAsJsonAsync("/api/explanations", explanation)).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync("/api/speech/clips", speech)).EnsureSuccessStatusCode();
        var before = await CacheHitsAsync();

        // Outside the demo both kinds of stored answer are counted (S16).
        (await owner.PostAsJsonAsync("/api/explanations", explanation)).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync("/api/speech/clips", speech)).EnsureSuccessStatusCode();
        Assert.Equal(before + 2, await CacheHitsAsync());

        var visitor = await EnterAsync(Demo());
        (await visitor.PostAsJsonAsync("/api/explanations", explanation)).EnsureSuccessStatusCode();
        (await visitor.PostAsJsonAsync("/api/explanations/stream", explanation)).EnsureSuccessStatusCode();
        (await visitor.PostAsJsonAsync("/api/speech/clips", speech)).EnsureSuccessStatusCode();
        Assert.Equal(before + 2, await CacheHitsAsync());
    }

    private async Task<int> CacheHitsAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AiCacheHits.CountAsync();
    }

    [Fact]
    public async Task Api_requests_are_limited_per_client()
    {
        var client = await EnterAsync(Demo(requestsPerMinute: 3));

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await client.GetAsync("/api/documents")).StatusCode);
        }

        // The demo login was the first request of the minute.
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task The_warm_up_resolves_every_planned_sentence_and_stores_vocabulary_explanations_and_audio()
    {
        var samples = Path.Combine(AppContext.BaseDirectory, "samples");
        var plan = DemoWarmupPlan.Load(Path.Combine(samples, "demo-warmup.json"));

        var exitCode = await DemoWarmup.RunAsync(fixture.Factory.Services, samples, NullLogger.Instance);

        Assert.Equal(0, exitCode);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var item in plan.Items.Where(i => i.Kind != "sentence"))
        {
            var normalized = HeadwordNormalizer.Normalize(item.Headword);
            Assert.True(await db.VocabularyItems.AnyAsync(v => v.UserId == SeededUser.Id && v.NormalizedHeadword == normalized), item.Headword);
            Assert.True(await db.GeneratedExplanations.AnyAsync(e => e.SelectedText == item.Selection), item.Selection);
            Assert.True(await db.AudioClips.AnyAsync(c => c.Text == item.Selection), item.Selection);
        }

        foreach (var item in plan.Items)
        {
            Assert.True(await db.AudioClips.AnyAsync(c => c.Text == item.Sentence), item.Sentence);
        }

        await fixture.CreateClient().PutAsJsonAsync("/api/me/settings", new { explanationLanguage = "en" });
    }

    [Fact]
    public async Task A_demo_needs_no_provider_keys()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused");
            b.UseSetting("Auth:Password", "x");
            b.UseSetting("Demo:Enabled", "true");
            b.UseSetting("Providers:Explanation:Type", "OpenRouter");
            b.UseSetting("Providers:Explanation:Model", "vendor/model");
            b.UseSetting("Providers:Speech:Type", "Soniox");
            b.UseSetting("Providers:Speech:Voices:de", "VoiceDe");
            b.UseSetting("Providers:Speech:Voices:en", "VoiceEn");
        });

        // Starts without any API key, because nothing in a demo calls a provider.
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/documents")).StatusCode);
    }

    [Theory]
    [InlineData("Soniox", "Voices:de and Voices:en are required")]
    public void A_demo_with_soniox_still_needs_the_voices_its_audio_was_made_with(string type, string message)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused");
            b.UseSetting("Auth:Password", "x");
            b.UseSetting("Demo:Enabled", "true");
            b.UseSetting("Providers:Speech:Type", type);
        });

        Assert.Contains(message, Record.Exception(() => factory.CreateClient())?.ToString() ?? string.Empty);
    }
}
