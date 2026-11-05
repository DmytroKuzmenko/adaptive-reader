using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Users;

namespace AdaptiveReader.Api.Tests;

/// <summary>Login, logout and the cookie itself (MVP_SPEC S14), against the real cookie authentication.</summary>
[Collection(ApiCollection.Name)]
public sealed class AuthenticationTests(ApiFixture fixture) : AuthTestBase(fixture)
{
    [Fact]
    public async Task Login_with_the_right_password_returns_the_user_and_sets_a_hardened_cookie()
    {
        var client = Factory.CreateBrowser();

        var response = await LoginAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.Equal(SeededUser.Id, me!.Id);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("adaptive_reader_session=", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);

        // Persistent for 30 days (not a session cookie).
        var expires = cookie.Split(';').Select(p => p.Trim()).Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase));
        var expiry = DateTimeOffset.Parse(expires["expires=".Length..], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange((expiry - DateTimeOffset.UtcNow).TotalDays, 29.9, 30.1);
    }

    [Fact]
    public async Task After_login_the_session_works_and_survives_further_requests()
    {
        var client = await SignedInBrowserAsync();

        for (var i = 0; i < 3; i++)
        {
            var me = await client.GetAsync("/api/me");
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        }
    }

    [Theory]
    [InlineData("wrong-password")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    [InlineData("correct-horse-battery-stapl")]
    [InlineData("correct-horse-battery-stapleX")]
    [InlineData("CORRECT-HORSE-BATTERY-STAPLE")]
    public async Task Login_with_a_wrong_or_missing_password_is_a_generic_401_and_sets_no_cookie(string? password)
    {
        var client = Factory.CreateBrowser();

        var response = await LoginAsync(client, password);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.InvalidCredentials);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task The_failure_response_does_not_reveal_why_the_password_was_refused()
    {
        var client = Factory.CreateBrowser();

        var bodies = new List<string>();
        foreach (var password in new[] { "wrong", "", new string('x', 5000), TestHost.Password[..^1] })
        {
            var response = await LoginAsync(client, password);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            bodies.Add($"{json.RootElement.GetProperty("title")}|{json.RootElement.GetProperty("code")}|{json.RootElement.GetProperty("status")}");
        }

        Assert.Single(bodies.Distinct());
        Assert.DoesNotContain("password", bodies[0].Replace("Sign-in failed.", string.Empty), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"password":5}""")]
    public async Task Malformed_login_bodies_are_400_and_never_authenticate(string body)
    {
        var client = Factory.CreateBrowser();

        var response = await client.PostAsync("/api/auth/login", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Logout_ends_the_session_and_clears_the_cookie()
    {
        var client = await SignedInBrowserAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/documents")).StatusCode);

        var logout = await client.PostAsync("/api/auth/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var cleared = Assert.Single(logout.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("adaptive_reader_session=;", cleared, StringComparison.Ordinal);
        Assert.Contains("expires=Thu, 01 Jan 1970", cleared, StringComparison.OrdinalIgnoreCase);

        await AssertProblemAsync(await client.GetAsync("/api/documents"), HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
        await AssertProblemAsync(await client.GetAsync("/api/me"), HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
    }

    [Fact]
    public async Task Logout_without_a_session_still_succeeds()
    {
        var client = Factory.CreateBrowser();

        var logout = await client.PostAsync("/api/auth/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
    }

    [Fact]
    public async Task A_tampered_cookie_is_not_a_session()
    {
        var client = Factory.CreateBrowser(handleCookies: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", "adaptive_reader_session=CfDJ8-this-is-not-a-valid-protected-ticket");

        await AssertProblemAsync(await client.SendAsync(request), HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
    }

    [Fact]
    public async Task A_copied_cookie_works_like_the_original_until_the_password_changes()
    {
        // Cookies are stateless tickets: a copy stays valid until it expires or the password is rotated (see next test).
        var login = await LoginAsync(Factory.CreateBrowser());
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        var replay = Factory.CreateBrowser(handleCookies: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", cookie);

        Assert.Equal(HttpStatusCode.OK, (await replay.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Cross_site_state_changing_requests_are_refused_but_same_origin_ones_work()
    {
        var client = await SignedInBrowserAsync();

        foreach (var site in new[] { "cross-site", "same-site" })
        {
            var request = new HttpRequestMessage(HttpMethod.Put, "/api/me/settings") { Content = JsonContent.Create(new { explanationLanguage = "en" }) };
            request.Headers.Add("Sec-Fetch-Site", site);
            await AssertProblemAsync(await client.SendAsync(request), HttpStatusCode.Forbidden, ErrorCodes.CrossSiteRequest);
        }

        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logout.Headers.Add("Sec-Fetch-Site", "cross-site");
        await AssertProblemAsync(await client.SendAsync(logout), HttpStatusCode.Forbidden, ErrorCodes.CrossSiteRequest);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode); // still signed in

        var sameOrigin = new HttpRequestMessage(HttpMethod.Put, "/api/me/settings") { Content = JsonContent.Create(new { explanationLanguage = "en" }) };
        sameOrigin.Headers.Add("Sec-Fetch-Site", "same-origin");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(sameOrigin)).StatusCode);

        // Reads are not state changing and are not blocked by this rule.
        var read = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        read.Headers.Add("Sec-Fetch-Site", "cross-site");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(read)).StatusCode);
    }

    [Fact]
    public async Task Responses_carry_security_headers_and_api_responses_are_not_cacheable()
    {
        var client = await SignedInBrowserAsync();

        var response = await client.GetAsync("/api/me");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }
}
