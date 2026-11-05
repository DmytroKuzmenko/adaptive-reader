using System.Text.Json.Serialization;
using AdaptiveReader.Api;
using AdaptiveReader.Api.Auth;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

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

// Cookie authentication with one shared password. Production requires Auth:Password and fails to start without it.
builder.Services.AddAppAuthentication(builder.Configuration, builder.Environment);
var forwardedHeadersEnabled = builder.Services.ConfigureForwardedHeaders(builder.Configuration);

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context => ErrorCodes.EnsureCode(context.ProblemDetails));
builder.Services.AddOpenApi();

var app = builder.Build();

var isDevelopmentLike = app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing");

// The compose file falls back to the development database password when .env does not set one. That is fine on a
// laptop and must never reach production.
if (!isDevelopmentLike
    && app.Configuration.GetConnectionString("Default")?.Contains("Password=adaptive_reader_dev", StringComparison.OrdinalIgnoreCase) == true)
{
    throw new InvalidOperationException(
        "The connection string uses the development database password. Set POSTGRES_PASSWORD in .env (see .env.example) before running in production.");
}

// `--migrate` (production): apply migrations, make sure the single user exists, then exit. It never starts the web
// server, never imports sample documents, and does not need the password. Run it explicitly on first install and on
// every update (docs/DEPLOYMENT.md); the application itself never migrates a production database.
if (args.Contains("--migrate"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Migrate");
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        await UserInitializer.EnsureUserAsync(db, logger);
        logger.LogInformation("The database is up to date.");
        return 0;
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "Migration failed. The database was not changed beyond what the failed migration left.");
        return 1;
    }
}

// Fail closed before anything else happens (including database work in Development): no usable password, no start.
_ = app.Services.GetRequiredService<IOptions<AuthOptions>>().Value;

// Forwarded headers first, so scheme and client IP are correct for everything below (cookies, rate limiting, logs).
if (forwardedHeadersEnabled)
{
    app.UseForwardedHeaders();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSecurityHeaders();

// Migrations and the sample seed are applied automatically in Development and in the integration tests only.
if (isDevelopmentLike)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseStartup");
    await DevelopmentSeeder.MigrateAndSeedAsync(db, Path.Combine(AppContext.BaseDirectory, "samples"), logger);
}
else
{
    await WarnAboutPendingMigrationsAsync(app);
    if (!forwardedHeadersEnabled)
    {
        app.Logger.LogWarning(
            "ForwardedHeaders:KnownProxies/KnownNetworks are not configured, so X-Forwarded-* headers are ignored. " +
            "Behind a reverse proxy every client then shares the proxy's address for login rate limiting. See docs/DEPLOYMENT.md.");
    }
}

if (app.Environment.HasSpa())
{
    app.UseSpaStaticFiles();
}

app.UseCrossSiteRequestProtection();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// The integration tests compare the document with the committed snapshot web/openapi/v1.json (ARCHITECTURE section 7).
if (isDevelopmentLike)
{
    var openApi = app.MapOpenApi();
    if (app.Environment.IsDevelopment())
    {
        openApi.AllowAnonymous(); // The API shape only, so it can be opened in a browser while developing.
    }
}

app.MapHealthEndpoints();
app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapDocumentEndpoints();
app.MapSpaFallback();

app.Run();
return 0;

static async Task WarnAboutPendingMigrationsAsync(WebApplication app)
{
    try
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        if (pending.Count > 0)
        {
            app.Logger.LogWarning(
                "{Count} database migration(s) are pending ({Migrations}). Run the --migrate step before using the application.",
                pending.Count,
                string.Join(", ", pending));
        }
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Could not check for pending migrations; is the database reachable?");
    }
}

// Makes the entry point visible to WebApplicationFactory in the integration tests.
public partial class Program;
