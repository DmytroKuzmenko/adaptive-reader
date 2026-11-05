using System.Net;
using AdaptiveReader.Api.Endpoints;

namespace AdaptiveReader.Api.Tests;

/// <summary>Five login attempts per minute per client IP (MVP_SPEC S14), also behind a trusted reverse proxy.</summary>
[Collection(ApiCollection.Name)]
public sealed class LoginRateLimitTests(ApiFixture fixture) : AuthTestBase(fixture)
{
    [Fact]
    public async Task The_sixth_attempt_within_a_minute_is_429_with_retry_after()
    {
        var client = Factory.CreateBrowser();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, "wrong")).StatusCode);
        }

        var blocked = await LoginAsync(client, "wrong");

        await AssertProblemAsync(blocked, HttpStatusCode.TooManyRequests, ErrorCodes.TooManyRequests);
        var retryAfter = int.Parse(blocked.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(retryAfter, 1, 60);
    }

    [Fact]
    public async Task While_blocked_even_the_correct_password_is_refused_and_no_session_is_created()
    {
        var client = Factory.CreateBrowser();
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(client, "wrong");
        }

        var blocked = await LoginAsync(client, TestHost.Password);

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.False(blocked.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Four_failures_followed_by_the_right_password_still_sign_in()
    {
        var client = Factory.CreateBrowser();
        for (var i = 0; i < 4; i++)
        {
            await LoginAsync(client, "wrong");
        }

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client)).StatusCode);
    }

    [Fact]
    public async Task The_limit_is_per_client_address()
    {
        var client = Factory.CreateBrowser();
        for (var i = 0; i < 6; i++)
        {
            await LoginAsync(client, "wrong", remoteIp: "198.51.100.1");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client, "wrong", remoteIp: "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, remoteIp: "198.51.100.2")).StatusCode);
    }

    [Fact]
    public async Task Other_endpoints_are_not_rate_limited()
    {
        var client = await SignedInBrowserAsync();

        for (var i = 0; i < 12; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        }
    }
}

/// <summary>A trusted proxy (10.0.0.2) may state the real client address; anyone else may not.</summary>
[Collection(ApiCollection.Name)]
public sealed class ForwardedHeadersTests(ApiFixture fixture)
    : AuthTestBase(fixture, builder => builder.UseSetting("ForwardedHeaders:KnownProxies:0", "10.0.0.2"))
{
    private static Task<HttpResponseMessage> WrongLoginAsync(HttpClient client, string proxyAddress, string? forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = System.Net.Http.Json.JsonContent.Create(new { password = "wrong" }),
        };
        request.Headers.Add(TestHost.RemoteIpHeader, proxyAddress);
        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        return client.SendAsync(request);
    }

    [Fact]
    public async Task Behind_a_trusted_proxy_the_limit_follows_the_forwarded_client_address()
    {
        var client = Factory.CreateBrowser();
        for (var i = 0; i < 5; i++)
        {
            await WrongLoginAsync(client, "10.0.0.2", "203.0.113.7");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongLoginAsync(client, "10.0.0.2", "203.0.113.7")).StatusCode);
        // A different visitor behind the same proxy is not affected.
        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongLoginAsync(client, "10.0.0.2", "203.0.113.8")).StatusCode);
    }

    [Fact]
    public async Task Forwarded_addresses_from_an_untrusted_sender_are_ignored()
    {
        var client = Factory.CreateBrowser();

        // An attacker rotating X-Forwarded-For must not get a fresh allowance per value.
        for (var i = 0; i < 5; i++)
        {
            await WrongLoginAsync(client, "192.0.2.50", $"203.0.113.{i + 10}");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongLoginAsync(client, "192.0.2.50", "203.0.113.99")).StatusCode);
    }

    [Fact]
    public async Task A_client_cannot_extend_the_chain_the_trusted_proxy_built()
    {
        var client = Factory.CreateBrowser();

        // ForwardLimit is 1: only the right-most entry (appended by the trusted proxy) counts, not what the client claimed.
        for (var i = 0; i < 5; i++)
        {
            await WrongLoginAsync(client, "10.0.0.2", $"198.18.0.{i}, 203.0.113.7");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongLoginAsync(client, "10.0.0.2", "198.18.0.99, 203.0.113.7")).StatusCode);
    }
}
