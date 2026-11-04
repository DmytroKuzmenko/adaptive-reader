using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Users;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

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

// Fail closed: until real authentication exists (Slice 5), every request acts as the seeded user, so the
// application must not start anywhere that could be reachable by someone else.
if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
{
    throw new InvalidOperationException(
        $"Refusing to start in the '{builder.Environment.EnvironmentName}' environment: authentication is not " +
        "implemented yet, so all requests would share the seeded user (SeededCurrentUser). " +
        "Run in Development, or wait for the authentication slice.");
}

// Numbers are JSON numbers only (no "12" strings); this also keeps the OpenAPI types plain `number`.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);

// A malformed or wrongly typed request body is a 400 ProblemDetails in every environment. By default Development
// rethrows the binding failure, which surfaces as a 500 even though the client is at fault.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

builder.Services.AddScoped<ICurrentUser, SeededCurrentUser>();
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context => ErrorCodes.EnsureCode(context.ProblemDetails));
builder.Services.AddOpenApi();

var app = builder.Build();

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

// The integration tests compare the document with the committed snapshot web/openapi/v1.json (ARCHITECTURE section 7).
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.MapOpenApi();
}

app.MapHealthEndpoints();
app.MapDocumentEndpoints();

app.Run();

// Makes the entry point visible to WebApplicationFactory in the integration tests.
public partial class Program;
