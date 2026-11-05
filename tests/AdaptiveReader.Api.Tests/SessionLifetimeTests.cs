using System.Net;
using System.Net.Http.Json;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// Cookies are encrypted tickets, not server-side sessions. They must survive an application restart (shared key ring)
/// and must stop working when the password is rotated.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SessionLifetimeTests(ApiFixture fixture) : IDisposable
{
    private readonly string _keys = Directory.CreateTempSubdirectory("ar-dp-keys-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_keys, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    private RealAuthFactory Host(string password) =>
        fixture.CreateRealAuthFactory(builder =>
        {
            builder.UseSetting("Auth:Password", password);
            builder.UseSetting("DataProtection:KeysPath", _keys);
        });

    private static async Task<string> LoginCookieAsync(RealAuthFactory factory, string password)
    {
        var response = await factory.CreateBrowser().PostAsJsonAsync("/api/auth/login", new { password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    }

    private static async Task<HttpStatusCode> MeWithCookieAsync(RealAuthFactory factory, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", cookie);
        return (await factory.CreateBrowser(handleCookies: false).SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task A_session_survives_an_application_restart_when_the_key_ring_is_persisted()
    {
        const string password = "first-long-password-1";
        string cookie;
        using (var first = Host(password))
        {
            cookie = await LoginCookieAsync(first, password);
            Assert.Equal(HttpStatusCode.OK, await MeWithCookieAsync(first, cookie));
        }

        using var restarted = Host(password);
        Assert.Equal(HttpStatusCode.OK, await MeWithCookieAsync(restarted, cookie));
    }

    [Fact]
    public async Task Rotating_the_password_signs_every_existing_session_out()
    {
        const string oldPassword = "first-long-password-2";
        string cookie;
        using (var first = Host(oldPassword))
        {
            cookie = await LoginCookieAsync(first, oldPassword);
        }

        using var rotated = Host("second-long-password-2");

        Assert.Equal(HttpStatusCode.Unauthorized, await MeWithCookieAsync(rotated, cookie));
        // The new password works, and the old one no longer does.
        Assert.Equal(HttpStatusCode.OK, await MeWithCookieAsync(rotated, await LoginCookieAsync(rotated, "second-long-password-2")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await rotated.CreateBrowser().PostAsJsonAsync("/api/auth/login", new { password = oldPassword })).StatusCode);
    }
}
