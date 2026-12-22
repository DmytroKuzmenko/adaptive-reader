using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Speech;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Providers.Speech;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S13 with the fake provider.</summary>
[Collection(ApiCollection.Name)]
public sealed class SpeechEndpointsTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly List<Guid> _users = [];

    private HttpClient Client => fixture.CreateClient();

    private FakeTextToSpeechProvider Fake => fixture.Factory.Services.GetRequiredService<FakeTextToSpeechProvider>();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => _users.Contains(u.Id)).ExecuteDeleteAsync();
    }

    private static string Unique(string prefix = "Guten Tag") => $"{prefix} {Guid.NewGuid():N}";

    private static async Task<ClipResponse> CreateAsync(HttpClient client, string text, string language = "de")
    {
        var response = await client.PostAsJsonAsync("/api/speech/clips", new { language, text });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ClipResponse>())!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_clip_is_generated_once_and_served_with_immutable_cache_headers()
    {
        var text = Unique();
        var calls = Fake.Calls;

        var first = await CreateAsync(Client, text);
        var second = await CreateAsync(Client, "  " + text.Replace(" ", "   ") + " ");

        Assert.False(first.Cached);
        Assert.True(second.Cached);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(calls + 1, Fake.Calls);

        var audio = await Client.GetAsync($"/api/speech/clips/{first.Id}");
        Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
        Assert.Equal("audio/mpeg", audio.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FakeTextToSpeechProvider.SilentMp3.Value, await audio.Content.ReadAsByteArrayAsync());
        var cache = audio.Headers.CacheControl!;
        Assert.True(cache.Private);
        Assert.Equal(TimeSpan.FromDays(365), cache.MaxAge);
        Assert.Contains(cache.Extensions, e => e.Name == "immutable");
        Assert.NotNull(audio.Headers.ETag);
    }

    [Fact]
    public async Task Casing_and_language_make_different_clips()
    {
        var text = Unique("IT");

        var upper = await CreateAsync(Client, text);
        var lower = await CreateAsync(Client, text.ToLowerInvariant());
        var english = await CreateAsync(Client, text, "en");

        Assert.Equal(3, new[] { upper.Id, lower.Id, english.Id }.Distinct().Count());
    }

    [Fact]
    public async Task The_stored_clip_carries_provider_model_voice_and_text()
    {
        var text = Unique();
        var clip = await CreateAsync(Client, text);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AudioClips.SingleAsync(c => c.Id == clip.Id);
        Assert.Equal(("fake", "fake-tts", "default", text, DocumentLanguage.De, SeededUser.Id), (row.Provider, row.Model, row.Voice, row.Text, row.Language, row.CreatedByUserId!.Value));
    }

    [Theory]
    [InlineData("de", "", ErrorCodes.InvalidText)]
    [InlineData("de", "   ", ErrorCodes.InvalidText)]
    [InlineData("fr", "Bonjour", ErrorCodes.InvalidLanguage)]
    [InlineData(null, "Hallo", ErrorCodes.InvalidLanguage)]
    public async Task Invalid_requests_are_400(string? language, string text, string code) =>
        await AssertProblemAsync(await Client.PostAsJsonAsync("/api/speech/clips", new { language, text }), HttpStatusCode.BadRequest, code);

    [Fact]
    public async Task Text_is_limited_to_500_characters_after_collapsing_whitespace()
    {
        await AssertProblemAsync(await Client.PostAsJsonAsync("/api/speech/clips", new { language = "de", text = new string('a', 501) }), HttpStatusCode.BadRequest, ErrorCodes.InvalidText);

        var spaced = new string('a', 250) + new string(' ', 400) + new string('b', 249);
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsJsonAsync("/api/speech/clips", new { language = "de", text = spaced })).StatusCode);
    }

    [Fact]
    public async Task Unknown_clips_are_404_and_anonymous_requests_401()
    {
        await AssertProblemAsync(await Client.GetAsync($"/api/speech/clips/{Guid.NewGuid()}"), HttpStatusCode.NotFound, ErrorCodes.ClipNotFound);
        await AssertProblemAsync(await fixture.CreateAnonymousClient().PostAsJsonAsync("/api/speech/clips", new { language = "de", text = "Hallo" }), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task A_provider_failure_is_503_and_stores_nothing()
    {
        var text = Unique();
        var failing = fixture.CreateClient(fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ITextToSpeechProvider, FailingSpeech>())));

        await AssertProblemAsync(await failing.PostAsJsonAsync("/api/speech/clips", new { language = "de", text }), HttpStatusCode.ServiceUnavailable, ErrorCodes.SpeechUnavailable);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().AudioClips.AnyAsync(c => c.Text == text));
    }

    [Fact]
    public async Task Concurrent_requests_for_one_text_store_one_clip()
    {
        var text = Unique();

        var clips = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateAsync(Client, text)));

        Assert.Single(clips.Select(c => c.Id).Distinct());
    }

    [Fact]
    public async Task Usage_lists_speech_with_characters_and_cache_hits_and_marks_the_cost_incomplete()
    {
        var id = Guid.CreateVersion7();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = id, ExplanationLanguage = "en", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        _users.Add(id);
        var client = fixture.CreateClient(fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddScoped<ICurrentUser>(_ => new FixedUser(id)))));
        var text = Unique("Hallo");
        await CreateAsync(client, text);
        await CreateAsync(client, text);

        var usage = (await client.GetFromJsonAsync<AiUsageResponse>("/api/me/ai-usage"))!;

        var speech = Assert.Single(usage.Items, i => i.Feature == "speech");
        Assert.Equal(("fake-tts", 1, 1, (long)text.Length), (speech.Model, speech.ProviderCalls, speech.CacheHits, speech.InputTokens));
        Assert.Null(speech.EstimatedCostUsd);
        Assert.False(usage.CostComplete);
    }

    [Fact]
    public async Task Me_reports_speech_as_available_in_testing() =>
        Assert.True((await Client.GetFromJsonAsync<MeResponse>("/api/me"))!.Features.Speech);

    private sealed class FailingSpeech : ITextToSpeechProvider
    {
        public string Name => "failing";

        public Task<SpeechResult> SynthesizeAsync(SpeechRequest request, CancellationToken ct) =>
            throw new SpeechProviderException("down");
    }

    private sealed class FixedUser(Guid id) : ICurrentUser
    {
        public Guid Id => id;
    }
}

/// <summary>The Soniox adapter against a stub HTTP handler (no network).</summary>
public class SonioxSpeechProviderTests
{
    private static readonly byte[] Mp3 = FakeTextToSpeechProvider.SilentMp3.Value;

    private static SpeechOptions Options(int timeoutSeconds = 30) => new()
    {
        Type = "Soniox",
        ApiKey = "soniox-key",
        Model = "tts-rt-v2",
        TimeoutSeconds = timeoutSeconds,
        Voices = new(StringComparer.OrdinalIgnoreCase) { ["de"] = "VoiceDe", ["en"] = "VoiceEn" },
    };

    private static (SonioxSpeechProvider Provider, Stub Handler) Create(Func<int, Task<HttpResponseMessage>> respond, int timeoutSeconds = 30)
    {
        var handler = new Stub(respond);
        return (new SonioxSpeechProvider(new HttpClient(handler), Options(timeoutSeconds), NullLogger<SonioxSpeechProvider>.Instance), handler);
    }

    private static HttpResponseMessage Audio() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Mp3) { Headers = { ContentType = new("audio/mpeg") } } };

    private static HttpResponseMessage Error(HttpStatusCode status, string type) =>
        new(status) { Content = new StringContent($$"""{"error_code":{{(int)status}},"error_type":"{{type}}","error_message":"x","request_id":"r1"}""", Encoding.UTF8, "application/json") };

    private static readonly SpeechRequest Request = new(DocumentLanguage.De, "Guten Tag", "VoiceDe");

    [Fact]
    public async Task The_request_matches_the_soniox_api_and_the_audio_is_returned()
    {
        var (provider, handler) = Create(_ => Task.FromResult(Audio()));

        var result = await provider.SynthesizeAsync(Request, CancellationToken.None);

        Assert.Equal((Mp3.Length, "audio/mpeg", "soniox", "tts-rt-v2", "VoiceDe"), (result.Audio.Length, result.ContentType, result.Provider, result.Model, result.Voice));
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://tts-rt.soniox.com/tts", request.Uri.ToString());
        Assert.Equal("Bearer soniox-key", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(
            """{"model":"tts-rt-v2","language":"de","voice":"VoiceDe","audio_format":"mp3","text":"Guten Tag"}""",
            body.RootElement.GetRawText());
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout, "deadline_exceeded")]
    [InlineData(HttpStatusCode.TooManyRequests, "rate_limited")]
    [InlineData(HttpStatusCode.InternalServerError, "internal")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "unavailable")]
    public async Task A_transient_failure_is_retried_once(HttpStatusCode status, string type)
    {
        var (provider, handler) = Create(n => Task.FromResult(n == 1 ? Error(status, type) : Audio()));

        await provider.SynthesizeAsync(Request, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "invalid_request")]
    [InlineData(HttpStatusCode.Unauthorized, "unauthenticated")]
    [InlineData(HttpStatusCode.PaymentRequired, "balance_exhausted")]
    [InlineData(HttpStatusCode.Forbidden, "permission_denied")]
    public async Task A_non_transient_failure_is_one_request(HttpStatusCode status, string type)
    {
        var (provider, handler) = Create(_ => Task.FromResult(Error(status, type)));

        var error = await Assert.ThrowsAsync<SpeechProviderException>(() => provider.SynthesizeAsync(Request, CancellationToken.None));

        Assert.Single(handler.Requests);
        Assert.Contains(type, error.Message);
    }

    [Fact]
    public async Task Two_transient_failures_give_up_after_exactly_two_requests()
    {
        var (provider, handler) = Create(_ => Task.FromResult(Error(HttpStatusCode.ServiceUnavailable, "unavailable")));

        await Assert.ThrowsAsync<SpeechProviderException>(() => provider.SynthesizeAsync(Request, CancellationToken.None));

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task A_network_error_and_a_timeout_are_transient()
    {
        var (provider, handler) = Create(async n =>
        {
            if (n == 1)
            {
                await Task.Delay(Timeout.Infinite, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3));
            }

            return Audio();
        }, timeoutSeconds: 1);

        await provider.SynthesizeAsync(Request, CancellationToken.None);
        Assert.Equal(2, handler.Requests.Count);

        var (network, networkHandler) = Create(n => n == 1 ? throw new HttpRequestException("reset") : Task.FromResult(Audio()));
        await network.SynthesizeAsync(Request, CancellationToken.None);
        Assert.Equal(2, networkHandler.Requests.Count);
    }

    [Fact]
    public async Task A_success_without_mp3_audio_is_a_failure_without_retry()
    {
        var (provider, handler) = Create(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") }));

        await Assert.ThrowsAsync<SpeechProviderException>(() => provider.SynthesizeAsync(Request, CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    private sealed record Captured(Uri Uri, string? Authorization, string Body);

    private sealed class Stub(Func<int, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(new Captured(request.RequestUri!, request.Headers.Authorization?.ToString(), await request.Content!.ReadAsStringAsync(ct)));
            var response = respond(Requests.Count);
            return await response.WaitAsync(ct);
        }
    }
}

/// <summary>Startup refuses an incomplete Soniox configuration.</summary>
public class SpeechStartupTests
{
    [Theory]
    [InlineData(null, "de", "ApiKey is required for Soniox")]
    [InlineData("key", null, "Voices:de and Voices:en are required")]
    [InlineData("key", "", "Voices:de and Voices:en are required")]
    public void Host_refuses_to_start_with_an_incomplete_speech_provider(string? key, string? deVoice, string message)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused");
            builder.UseSetting("Auth:Password", "production-password");
            builder.UseSetting("Providers:Speech:Type", "Soniox");
            builder.UseSetting("Providers:Speech:ApiKey", key);
            builder.UseSetting("Providers:Speech:Voices:de", deVoice);
        });

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.Contains(message, exception?.ToString() ?? string.Empty);
    }
}
