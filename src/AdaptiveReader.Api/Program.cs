using System.Threading.RateLimiting;
using AdaptiveReader.Api.Auth;
using AdaptiveReader.Api.Demo;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Speech;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Core.Vocabulary;
using AdaptiveReader.Providers.Explanations;
using AdaptiveReader.Providers.Speech;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

// Structured logging: readable single-line output while developing, JSON with scopes (trace id) everywhere else.
builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddSimpleConsole(options =>
    {
        options.SingleLine = true;
        options.TimestampFormat = "HH:mm:ss ";
    });
}
else
{
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "O";
    });
}

// The connection string is read when the context is first resolved so that host-level overrides (tests) apply.
builder.Services.AddDbContext<AppDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("Default")
        ?? throw new InvalidOperationException(
            "Connection string 'ConnectionStrings:Default' is not configured. See README, 'Run locally'.");
    options.UseNpgsql(connectionString);
});

// Numbers are JSON numbers only (no "12" strings); this also keeps the OpenAPI types plain `number`.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);

// A malformed or wrongly typed request body is a 400 ProblemDetails in every environment. By default Development
// rethrows the binding failure, which surfaces as a 500 even though the client is at fault.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

// --- Authentication (MVP_SPEC S14, DECISIONS D6) ---------------------------------------------------------------

builder.Services.AddOptions<AuthOptions>()
    .Bind(builder.Configuration.GetSection(AuthOptions.SectionName))
    .Validate(
        o => !string.IsNullOrWhiteSpace(o.Password),
        "Auth:Password is not configured. Set it with `dotnet user-secrets set Auth:Password <value>` or the " +
        "Auth__Password environment variable (see README).")
    .Validate(o => o.LoginPermitLimit >= 1, "Auth:LoginPermitLimit must be at least 1.")
    .ValidateOnStart();

var keysDirectory = builder.Configuration[$"{AuthOptions.SectionName}:{nameof(AuthOptions.KeysDirectory)}"];
if (!string.IsNullOrWhiteSpace(keysDirectory))
{
    // Keeps cookies valid across container restarts; the directory is a mounted volume in the container.
    builder.Services.AddDataProtection()
        .SetApplicationName("AdaptiveReader")
        .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
}

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "adaptive_reader_auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        // Development serves plain http on localhost; everywhere else TLS is terminated by the proxy and the
        // forwarded scheme is https, so the cookie is always Secure in production.
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
        // An API never redirects to a login page: the SPA reacts to 401.
        options.Events.OnRedirectToLogin = context =>
            WriteProblemAsync(context.HttpContext, StatusCodes.Status401Unauthorized, "Authentication required.", ErrorCodes.Unauthenticated);
        options.Events.OnRedirectToAccessDenied = context =>
            WriteProblemAsync(context.HttpContext, StatusCodes.Status403Forbidden, "Access denied.", ErrorCodes.RequestFailed);
    });

// Fail closed: every endpoint requires a signed-in user unless it explicitly allows anonymous access.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, ClaimsCurrentUser>();
builder.Services.AddScoped<VocabularyService>();

// --- Demo (MVP_SPEC S17) ------------------------------------------------------------------------------------------
// A public, read-only instance: providers answer only from storage, so no request can cost money, and API keys are
// therefore not needed. Provider types and voices still are, because the stored audio is keyed by them.
var demo = builder.Configuration.GetSection(DemoOptions.SectionName).Get<DemoOptions>() ?? new DemoOptions();
builder.Services.AddSingleton(demo);
// Anonymous visitors must not grow the database.
builder.Services.AddSingleton(new CacheHitRecording(!demo.Enabled));

// --- Explanations (MVP_SPEC S12, ARCHITECTURE §6.1, DECISIONS D15) -----------------------------------------------

var explanationOptions = builder.Configuration.GetSection(ExplanationOptions.SectionName).Get<ExplanationOptions>() ?? new ExplanationOptions();
var explanationError = ValidateExplanationOptions(explanationOptions, demo.Enabled);
if (explanationError is not null)
{
    throw new InvalidOperationException($"Invalid {ExplanationOptions.SectionName} configuration: {explanationError}");
}

builder.Services.AddSingleton(explanationOptions);
builder.Services.AddSingleton(new ExplanationAvailability(
    demo.Enabled || !explanationOptions.IsFake || builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")));
if (demo.Enabled)
{
    builder.Services.AddSingleton<IExplanationProvider, DemoMode.StoredOnlyExplanations>();
}
else if (explanationOptions.IsFake)
{
    builder.Services.AddSingleton<FakeExplanationProvider>();
    builder.Services.AddSingleton<IExplanationProvider>(services => services.GetRequiredService<FakeExplanationProvider>());
}
else
{
    builder.Services.AddSingleton(_ => OpenAIChatClientFactory.Create(explanationOptions));
    builder.Services.AddSingleton<IExplanationProvider, ChatClientExplanationProvider>();
}

builder.Services.AddScoped<ExplanationService>();

// --- Speech (MVP_SPEC S13, ARCHITECTURE §6.2, DECISIONS D19) --------------------------------------------------------

var speechOptions = builder.Configuration.GetSection(SpeechOptions.SectionName).Get<SpeechOptions>() ?? new SpeechOptions();
var speechError = ValidateSpeechOptions(speechOptions, demo.Enabled);
if (speechError is not null)
{
    throw new InvalidOperationException($"Invalid {SpeechOptions.SectionName} configuration: {speechError}");
}

builder.Services.AddSingleton(speechOptions);
builder.Services.AddSingleton(new SpeechAvailability(
    demo.Enabled || !speechOptions.IsFake || builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")));
if (demo.Enabled)
{
    builder.Services.AddSingleton<ITextToSpeechProvider>(new DemoMode.StoredOnlySpeech(
        speechOptions.IsFake ? FakeTextToSpeechProvider.ProviderName : SonioxSpeechProvider.ProviderName));
}
else if (speechOptions.IsFake)
{
    builder.Services.AddSingleton<FakeTextToSpeechProvider>();
    builder.Services.AddSingleton<ITextToSpeechProvider>(services => services.GetRequiredService<FakeTextToSpeechProvider>());
}
else
{
    // No retry handler on this client: the adapter's two attempts are the only retries (MVP_SPEC S13).
    builder.Services.AddHttpClient<ITextToSpeechProvider, SonioxSpeechProvider>();
}

builder.Services.AddScoped<SpeechService>();
builder.Services.AddSingleton(builder.Configuration.GetSection(PricingOptions.SectionName).Get<PricingOptions>() ?? new PricingOptions());

// --- Telemetry (DECISIONS D16) -------------------------------------------------------------------------------------
// Traces and metrics are always collected in-process; they leave the process only when an OTLP endpoint is configured
// (OTEL_EXPORTER_OTLP_ENDPOINT), for example the trace viewer of the `observability` compose profile.
var telemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("adaptive-reader"))
    .WithTracing(tracing => tracing
        // API requests only: the SPA's static files would bury the interesting traces.
        .AddAspNetCoreInstrumentation(options => options.Filter = context => context.Request.Path.StartsWithSegments("/api"))
        .AddHttpClientInstrumentation()
        .AddSource(AiTelemetry.Name, OpenAIChatClientFactory.TelemetrySourceName))
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter(AiTelemetry.Name, OpenAIChatClientFactory.TelemetrySourceName));
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    telemetry.UseOtlpExporter();
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthEndpoints.LoginRateLimitPolicy, context =>
    {
        var limit = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>()
            .Value.LoginPermitLimit;
        return RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    });
    if (demo.Enabled)
    {
        // A public demo: every API request counts against the client's per-minute budget (MVP_SPEC S17).
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            context.Request.Path.StartsWithSegments("/api")
                ? RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = demo.RequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter("static"));
    }

    options.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var title = context.HttpContext.Request.Path.StartsWithSegments("/api/auth/login")
            ? "Too many login attempts. Try again in a minute."
            : "Too many requests. Try again in a minute.";
        await WriteProblemAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, title, ErrorCodes.RateLimited);
    };
});

// Behind the reverse proxy (DECISIONS D14): trust X-Forwarded-For/-Proto only from configured networks, so the
// login rate limit sees the real client address and the cookie is issued as Secure.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Entries may also be comma-separated lists, so one environment variable can carry several networks.
    var networks = (builder.Configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [])
        .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    foreach (var network in networks)
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context => ErrorCodes.EnsureCode(context.ProblemDetails));
builder.Services.AddOpenApi();

// Disposed on every way out: the console logger writes on a background thread, and only disposal makes a command
// below that exits right after logging wait for its last messages.
await using var app = builder.Build();

// `--migrate`: apply migrations, create the owner user, and exit (production deployment step, DECISIONS D14).
if (args.Contains("--migrate"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseMigrator");
    await DatabaseMigrator.MigrateAsync(db, logger);
    return;
}

// `--demo-warmup`: fill the demo database with the samples and pre-generated AI output, then exit (MVP_SPEC S17).
if (args.Contains("--demo-warmup"))
{
    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DemoWarmup");
    if (demo.Enabled)
    {
        logger.LogError("Run the demo warm-up with Demo:Enabled=false and real providers; a demo instance cannot generate anything.");
        Environment.ExitCode = 2;
        return;
    }

    // Fake output would be stored and then shown to every visitor as if it were real.
    if ((explanationOptions.IsFake || speechOptions.IsFake) && !args.Contains("--allow-fake-providers"))
    {
        logger.LogError("The demo warm-up needs real explanation and speech providers, and at least one is Fake; nothing was written. To try it locally with fake output, add --allow-fake-providers.");
        Environment.ExitCode = 2;
        return;
    }

    Environment.ExitCode = await DemoWarmup.RunAsync(app.Services, Path.Combine(AppContext.BaseDirectory, "samples"), logger);
    return;
}

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

// Migrations and the sample seed are applied automatically in Development and in the integration tests only.
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseStartup");
    await DevelopmentSeeder.MigrateAndSeedAsync(db, Path.Combine(AppContext.BaseDirectory, "samples"), logger);
}

// The built Angular app (container image only). Static files are served before authentication: the SPA itself is
// public, the data behind /api is not.
var spaIndex = app.Environment.WebRootPath is { } webRoot ? Path.Combine(webRoot, "index.html") : null;
var hostsSpa = spaIndex is not null && File.Exists(spaIndex);
if (hostsSpa)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseRouting();
if (demo.Enabled)
{
    app.UseDemoReadOnly();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// The integration tests compare the document with the committed snapshot web/openapi/v1.json (ARCHITECTURE section 7).
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapHealthEndpoints();
app.MapAuthEndpoints();
app.MapDemoEndpoints();
app.MapMeEndpoints();
app.MapDocumentEndpoints();
app.MapVocabularyEndpoints();
app.MapExplanationEndpoints();
app.MapUsageEndpoints();
app.MapSpeechEndpoints();

if (hostsSpa)
{
    // Client-side routes (/library, /read/...) get index.html; unknown /api routes stay 404 ProblemDetails.
    app.MapFallback("/api/{**rest}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound))
        .ExcludeFromDescription();
    app.MapFallbackToFile("index.html", new StaticFileOptions
    {
        OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
    }).AllowAnonymous();
}

app.Run();

static string? ValidateExplanationOptions(ExplanationOptions options, bool demo)
{
    if (options.Type is not ("Fake" or "OpenRouter" or "OpenAI"))
    {
        return "Type must be Fake, OpenRouter, or OpenAI.";
    }

    if (options.TimeoutSeconds is < 1 or > 120)
    {
        return "TimeoutSeconds must be between 1 and 120.";
    }

    if (!options.IsFake && string.IsNullOrWhiteSpace(options.Model))
    {
        return "Model is required for a real provider.";
    }

    // A demo never calls the provider, so it needs no key.
    return !demo && !options.IsFake && string.IsNullOrWhiteSpace(options.ApiKey)
        ? $"ApiKey is required for {options.Type} (dotnet user-secrets or the Providers__Explanation__ApiKey variable)."
        : null;
}

static string? ValidateSpeechOptions(SpeechOptions options, bool demo)
{
    if (options.Type is not ("Fake" or "Soniox"))
    {
        return "Type must be Fake or Soniox.";
    }

    if (options.TimeoutSeconds is < 1 or > 120)
    {
        return "TimeoutSeconds must be between 1 and 120.";
    }

    if (options.IsFake)
    {
        return null;
    }

    if (!demo && string.IsNullOrWhiteSpace(options.ApiKey))
    {
        return "ApiKey is required for Soniox (dotnet user-secrets or the Providers__Speech__ApiKey variable).";
    }

    // Voices are chosen by listening, not assumed (DECISIONS D19).
    // Empty values count as missing: compose passes unset variables as empty strings.
    return !string.IsNullOrWhiteSpace(options.Voices.GetValueOrDefault("de")) && !string.IsNullOrWhiteSpace(options.Voices.GetValueOrDefault("en"))
        ? null
        : "Voices:de and Voices:en are required for Soniox.";
}

static Task WriteProblemAsync(HttpContext context, int status, string title, string code)
{
    context.Response.StatusCode = status;
    return context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
    {
        HttpContext = context,
        ProblemDetails = new ProblemDetails
        {
            Status = status,
            Title = title,
            Extensions = { ["code"] = code },
        },
    }).AsTask();
}

// Makes the entry point visible to WebApplicationFactory in the integration tests.
public partial class Program;
