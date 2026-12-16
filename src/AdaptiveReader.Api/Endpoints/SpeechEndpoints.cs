using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Persistence;
using AdaptiveReader.Core.Speech;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace AdaptiveReader.Api.Endpoints;

public sealed record CreateClipRequest(string? Language, string? Text);

public sealed record ClipResponse(Guid Id, string ContentType, bool Cached);

/// <summary>MVP_SPEC S15 for speech: a real provider is configured, or Development/Testing with the fake.</summary>
public sealed record SpeechAvailability(bool IsAvailable);

public static class SpeechEndpoints
{
    public static IEndpointRouteBuilder MapSpeechEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/speech/clips").WithTags("Speech");

        group.MapPost("/", CreateClip)
            .WithName("CreateClip")
            .Produces<ClipResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/{id:guid}", GetClip)
            .WithName("GetClip")
            .Produces(StatusCodes.Status200OK, contentType: "audio/mpeg")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> CreateClip(
        CreateClipRequest request,
        ICurrentUser user,
        SpeechService speech,
        SpeechAvailability availability,
        CancellationToken ct)
    {
        if (!availability.IsAvailable)
        {
            return Problems.SpeechUnavailable();
        }

        if (!DocumentLanguageExtensions.TryFromCode(request.Language, out var language))
        {
            return Problems.BadRequest("Language must be 'de' or 'en'.", ErrorCodes.InvalidLanguage);
        }

        try
        {
            var (clip, cached) = await speech.GetOrCreateAsync(user.Id, language, request.Text, ct);
            return Results.Ok(new ClipResponse(clip.Id, clip.ContentType, cached));
        }
        catch (SpeechRequestException ex)
        {
            return Problems.BadRequest(ex.Message, ErrorCodes.InvalidText);
        }
        catch (SpeechProviderException)
        {
            return Problems.SpeechUnavailable();
        }
    }

    /// <summary>
    /// The audio itself. A clip never changes once stored, so the browser may keep it for a year; it is private
    /// because the endpoint needs the session cookie.
    /// </summary>
    private static async Task<IResult> GetClip(Guid id, AppDbContext db, HttpContext context, CancellationToken ct)
    {
        var clip = await db.AudioClips.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { c.Data, c.ContentType })
            .SingleOrDefaultAsync(ct);
        if (clip is null)
        {
            return Problems.ClipNotFound();
        }

        context.Response.Headers[HeaderNames.CacheControl] = "private, max-age=31536000, immutable";
        return Results.Bytes(clip.Data, clip.ContentType, entityTag: new EntityTagHeaderValue($"\"{id:N}\""));
    }
}
