using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace AdaptiveReader.Api.Auth;

/// <summary>Composition of cookie authentication, the deny-by-default authorization policy, login rate limiting and proxy support (ARCHITECTURE section 8).</summary>
public static class AuthSetup
{
    public const string LoginRateLimitPolicy = "login";
    public const string SessionStampClaim = "ar:stamp";

    /// <summary>Failed or not, this many login requests per client IP and window are allowed (MVP_SPEC S14).</summary>
    public const int LoginPermitLimit = 5;

    public static readonly TimeSpan LoginWindow = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);

    public static IServiceCollection AddAppAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();
        services.AddOptions<AuthOptions>().BindConfiguration(AuthOptions.SectionName).ValidateOnStart();
        services.AddSingleton<PasswordVerifier>();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, ClaimsCurrentUser>();

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "adaptive_reader_session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
                options.Cookie.Path = "/";
                // Secure everywhere except plain-HTTP local development, where the browser would drop the cookie.
                options.Cookie.SecurePolicy = environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest
                    : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = SessionLifetime;
                options.SlidingExpiration = true;
                options.Events = new CookieAuthenticationEvents
                {
                    // An API answers 401/403; it never redirects to a login page. StatusCodePages adds the ProblemDetails body.
                    OnRedirectToLogin = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    },
                    OnRedirectToAccessDenied = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    },
                    OnValidatePrincipal = RejectCookiesFromAnotherPassword,
                };
            });

        // Deny by default: every endpoint that does not say otherwise (including unknown /api routes) needs a signed-in user.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask; // StatusCodePages writes the ProblemDetails body (code too_many_requests).
            };
            options.AddPolicy(LoginRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    ClientKey(httpContext),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = LoginPermitLimit,
                        Window = LoginWindow,
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    }));
        });

        // Optional: keep the cookie encryption keys on a volume so sessions survive a container restart or update.
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
        {
            services.AddDataProtection()
                .SetApplicationName("adaptive-reader")
                .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        return services;
    }

    /// <summary>
    /// Trusts <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> only from the proxies listed in
    /// <c>ForwardedHeaders:KnownProxies</c> (IP addresses) and <c>ForwardedHeaders:KnownNetworks</c> (CIDR ranges).
    /// With neither configured the headers are ignored, which is the safe default.
    /// </summary>
    /// <returns><c>true</c> when forwarded headers are enabled.</returns>
    public static bool ConfigureForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var proxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        var networks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
        proxies = [.. proxies.Where(p => !string.IsNullOrWhiteSpace(p))];
        networks = [.. networks.Where(n => !string.IsNullOrWhiteSpace(n))];
        if (proxies.Length == 0 && networks.Length == 0)
        {
            return false;
        }

        var knownProxies = proxies.Select(p => IPAddress.TryParse(p.Trim(), out var ip)
            ? ip
            : throw new InvalidOperationException($"ForwardedHeaders:KnownProxies contains '{p}', which is not an IP address.")).ToList();
        var knownNetworks = networks.Select(n => System.Net.IPNetwork.TryParse(n.Trim(), out var network)
            ? network
            : throw new InvalidOperationException($"ForwardedHeaders:KnownNetworks contains '{n}', which is not a CIDR range such as 172.30.0.0/24.")).ToList();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var proxy in knownProxies)
            {
                options.KnownProxies.Add(proxy);
            }

            foreach (var network in knownNetworks)
            {
                options.KnownIPNetworks.Add(network);
            }

            // One proxy hop: the entry the trusted proxy appended, never one a client made up.
            options.ForwardLimit = 1;
        });
        return true;
    }

    /// <summary>
    /// CSRF defence in depth on top of SameSite=Lax and JSON-only bodies: browsers tag every request with
    /// <c>Sec-Fetch-Site</c>, and a state-changing API request that is not same-origin is refused. Clients that do not
    /// send the header (curl, tests) are not browsers acting on a victim's behalf and are unaffected.
    /// </summary>
    public static IApplicationBuilder UseCrossSiteRequestProtection(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api")
                && !HttpMethods.IsGet(context.Request.Method)
                && !HttpMethods.IsHead(context.Request.Method)
                && !HttpMethods.IsOptions(context.Request.Method)
                && context.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site)
                && !string.Equals(site, "same-origin", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(site, "none", StringComparison.OrdinalIgnoreCase))
            {
                await Problems.Forbidden("Cross-site requests are not allowed.", ErrorCodes.CrossSiteRequest).ExecuteAsync(context);
                return;
            }

            await next();
        });

    /// <summary>Basic response hardening; API responses carry personal data and are never stored by caches.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.OnStarting(() =>
                {
                    if (!context.Response.Headers.ContainsKey(HeaderNames.CacheControl))
                    {
                        context.Response.Headers.CacheControl = "no-store";
                    }

                    return Task.CompletedTask;
                });
            }

            return next();
        });

    /// <summary>The session identity: the one user's id plus the stamp of the password the session was started with.</summary>
    public static ClaimsPrincipal CreatePrincipal(Guid userId, PasswordVerifier verifier) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(SessionStampClaim, verifier.SessionStamp),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme));

    private static async Task RejectCookiesFromAnotherPassword(CookieValidatePrincipalContext context)
    {
        var verifier = context.HttpContext.RequestServices.GetRequiredService<PasswordVerifier>();
        if (!verifier.IsCurrentStamp(context.Principal?.FindFirstValue(SessionStampClaim)))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }

    /// <summary>The client IP (as corrected by forwarded-headers handling); one bucket per address.</summary>
    private static string ClientKey(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return "unknown";
        }

        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }
}
