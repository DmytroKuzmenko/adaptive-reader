using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace AdaptiveReader.Api;

/// <summary>
/// Serves the compiled Angular app from <c>wwwroot</c> (present in the container image, absent while developing,
/// where <c>ng serve</c> does it). The files are public; everything under <c>/api</c> keeps its own authorization.
/// </summary>
public static class SpaHosting
{
    public static bool HasSpa(this IWebHostEnvironment environment) =>
        environment.WebRootFileProvider.GetFileInfo("index.html").Exists;

    public static void UseSpaStaticFiles(this WebApplication app) =>
        app.UseStaticFiles(StaticFiles());

    /// <summary>
    /// Unknown <c>/api</c> paths are a JSON 404 for signed-in users (and 401 for anonymous ones, through the fallback
    /// policy), never the SPA page. Any other path without a file extension is a client-side route and gets index.html.
    /// </summary>
    public static void MapSpaFallback(this WebApplication app)
    {
        app.MapFallback("/api/{**path}", () => Results.NotFound())
            .RequireAuthorization()
            .ExcludeFromDescription();

        if (app.Environment.HasSpa())
        {
            app.MapFallbackToFile("{*path:nonfile}", "index.html", StaticFiles())
                .AllowAnonymous();
        }
    }

    private static StaticFileOptions StaticFiles() => new()
    {
        OnPrepareResponse = context =>
        {
            var headers = context.Context.Response.Headers;
            var name = context.File.Name;
            if (string.Equals(name, "index.html", StringComparison.OrdinalIgnoreCase))
            {
                // The shell names the current hashed bundles; it must be re-validated on every visit.
                headers.CacheControl = "no-cache";
            }
            else if (name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                     || name.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            {
                // The production build content-hashes these file names.
                headers.CacheControl = "public,max-age=31536000,immutable";
            }
        },
    };
}
