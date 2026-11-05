using System.Net;
using System.Net.Http.Json;
using System.Text;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdaptiveReader.Api.Tests;

/// <summary><c>GET /api/me</c> and <c>PUT /api/me/settings</c> (MVP_SPEC S15).</summary>
[Collection(ApiCollection.Name)]
public sealed class UserSettingsTests(ApiFixture fixture) : AuthTestBase(fixture), IAsyncLifetime
{
    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var scope = Fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Users.Where(u => u.Id == SeededUser.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExplanationLanguage, "en"));
    }

    [Fact]
    public async Task Me_returns_the_identity_the_language_and_the_feature_flags()
    {
        var client = await SignedInBrowserAsync();

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = (await response.Content.ReadFromJsonAsync<MeResponse>())!;
        Assert.Equal(SeededUser.Id, me.Id);
        Assert.Equal("en", me.ExplanationLanguage);
        // No explanation or speech provider exists yet (Slices 8 and 9), so neither feature is available.
        Assert.False(me.Features.Explanations);
        Assert.False(me.Features.Speech);

        using var json = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/api/me"));
        foreach (var name in new[] { "id", "explanationLanguage", "features" })
        {
            Assert.True(json.RootElement.TryGetProperty(name, out _), $"missing property {name}");
        }
    }

    [Theory]
    [InlineData("uk", "uk")]
    [InlineData("DE", "de")]
    [InlineData("  ru  ", "ru")]
    [InlineData("pt-BR", "pt-br")]
    [InlineData("zh-Hans", "zh-hans")]
    public async Task Putting_a_valid_language_saves_it_in_normalised_form(string sent, string stored)
    {
        var client = await SignedInBrowserAsync();

        var response = await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = sent });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(stored, (await response.Content.ReadFromJsonAsync<MeResponse>())!.ExplanationLanguage);
        Assert.Equal(stored, (await client.GetFromJsonAsync<MeResponse>("/api/me"))!.ExplanationLanguage);

        // It is persisted in the database, not just echoed.
        await using var scope = Fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(stored, (await db.Users.AsNoTracking().SingleAsync(u => u.Id == SeededUser.Id)).ExplanationLanguage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("e")]
    [InlineData("english-language")]
    [InlineData("en_US")]
    [InlineData("en us")]
    [InlineData("12")]
    [InlineData("en-")]
    [InlineData("abcdefghijk")]
    public async Task Putting_an_invalid_language_is_400_and_changes_nothing(string? language)
    {
        var client = await SignedInBrowserAsync();

        var response = await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = language });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.InvalidExplanationLanguage);
        Assert.Equal("en", (await client.GetFromJsonAsync<MeResponse>("/api/me"))!.ExplanationLanguage);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{"explanationLanguage":5}""")]
    public async Task Malformed_settings_bodies_are_400(string body)
    {
        var client = await SignedInBrowserAsync();

        var response = await client.PutAsync("/api/me/settings", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Settings_require_a_session()
    {
        var client = Factory.CreateBrowser();

        var put = await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = "de" });
        var get = await client.GetAsync("/api/me");

        await AssertProblemAsync(put, HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
        await AssertProblemAsync(get, HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
    }

    [Fact]
    public async Task The_setting_survives_signing_out_and_in_again()
    {
        var client = await SignedInBrowserAsync();
        await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = "uk" });
        await client.PostAsync("/api/auth/logout", content: null);

        var again = await SignedInBrowserAsync();

        Assert.Equal("uk", (await again.GetFromJsonAsync<MeResponse>("/api/me"))!.ExplanationLanguage);
    }

    [Fact]
    public async Task Login_reports_the_same_user_shape_as_me()
    {
        var client = Factory.CreateBrowser();
        await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = "uk" }); // anonymous: refused
        await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == SeededUser.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExplanationLanguage, "de"));
        }

        var login = await LoginAsync(client);

        var me = (await login.Content.ReadFromJsonAsync<MeResponse>())!;
        Assert.Equal("de", me.ExplanationLanguage);
        Assert.Equal(SeededUser.Id, me.Id);
    }
}
