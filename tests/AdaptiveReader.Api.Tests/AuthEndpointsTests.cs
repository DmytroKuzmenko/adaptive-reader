using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Hosting;

namespace AdaptiveReader.Api.Tests;

/// <summary>MVP_SPEC S14 and S15 (without features): login, logout, 401, rate limit, current user and settings.</summary>
[Collection(ApiCollection.Name)]
public sealed class AuthEndpointsTests(ApiFixture fixture)
{
    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("GET", "/api/documents")]
    [InlineData("GET", "/api/me")]
    [InlineData("PUT", "/api/me/settings")]
    [InlineData("POST", "/api/documents")]
    [InlineData("GET", "/api/nope")]
    public async Task Api_endpoints_return_401_problem_without_a_cookie(string method, string path)
    {
        using var client = fixture.CreateAnonymousClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "GET" ? null : JsonContent.Create(new { }),
        };

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task Health_is_anonymous()
    {
        using var client = fixture.CreateAnonymousClient();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_with_the_password_sets_a_secure_http_only_cookie_that_unlocks_the_api()
    {
        using var anonymous = fixture.CreateAnonymousClient();

        var login = await anonymous.PostAsJsonAsync("/api/auth/login", new { password = ApiFixture.Password });

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var setCookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), h => h.StartsWith("adaptive_reader_auth=", StringComparison.Ordinal))
            .ToLowerInvariant();
        Assert.Contains("httponly", setCookie);
        Assert.Contains("secure", setCookie);
        Assert.Contains("samesite=lax", setCookie);
        Assert.Contains("expires=", setCookie);

        using var client = fixture.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("Cookie", ApiFixture.AuthCookieFrom(login));
        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");
        Assert.Equal(SeededUser.Id, me!.Id);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/documents")).StatusCode);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Login_with_a_wrong_password_is_401_and_sets_no_cookie(string? password)
    {
        using var client = fixture.CreateAnonymousClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { password });

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.InvalidCredentials);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Logout_expires_the_cookie()
    {
        using var client = fixture.CreateClient();

        var response = await client.PostAsync("/api/auth/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), h => h.StartsWith("adaptive_reader_auth=", StringComparison.Ordinal));
        Assert.Contains("expires=Thu, 01 Jan 1970", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_is_rate_limited_to_five_attempts_per_minute()
    {
        // Its own host, so the limiter starts empty and uses the production default of 5.
        await using var factory = fixture.Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Auth:LoginPermitLimit", "5"));
        using var client = fixture.CreateAnonymousClient(factory);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/login", new { password = "wrong" });
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        // The sixth attempt is refused even with the right password.
        var limited = await client.PostAsJsonAsync("/api/auth/login", new { password = ApiFixture.Password });

        await AssertProblemAsync(limited, HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        Assert.True(limited.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Settings_update_changes_the_explanation_language()
    {
        using var client = fixture.CreateClient();
        try
        {
            var response = await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = " ru " });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("ru", (await response.Content.ReadFromJsonAsync<MeResponse>())!.ExplanationLanguage);
            Assert.Equal("ru", (await client.GetFromJsonAsync<MeResponse>("/api/me"))!.ExplanationLanguage);
        }
        finally
        {
            await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = "en" });
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("r")]
    [InlineData("russian-lang")]
    [InlineData("ru_RU")]
    [InlineData("12")]
    public async Task Settings_reject_values_that_are_not_language_tags(string? value)
    {
        using var client = fixture.CreateClient();

        var response = await client.PutAsJsonAsync("/api/me/settings", new { explanationLanguage = value });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.InvalidExplanationLanguage);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de-AT")]
    [InlineData("zh-Hant")]
    public void Language_tags_of_two_to_ten_characters_are_accepted(string value) =>
        Assert.True(MeEndpoints.IsLanguageTag(value));
}
