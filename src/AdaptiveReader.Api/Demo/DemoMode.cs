using System.Runtime.CompilerServices;
using AdaptiveReader.Api.Endpoints;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Speech;

namespace AdaptiveReader.Api.Demo;

/// <summary>
/// The pieces that make a public demo safe (MVP_SPEC S17): every write is refused, and the providers can only fail,
/// so a request that would need a model call (a cache miss, or *Regenerate*) gets 503 and never costs money.
/// </summary>
public static class DemoMode
{
    /// <summary>Writes a demo visitor may make: signing in and asking for stored explanations and audio.</summary>
    private static readonly string[] AllowedWritePrefixes = ["/api/auth/", "/api/explanations", "/api/speech/clips"];

    public static bool IsBlockedWrite(HttpRequest request) =>
        request.Path.StartsWithSegments("/api")
        && !HttpMethods.IsGet(request.Method)
        && !HttpMethods.IsHead(request.Method)
        && !AllowedWritePrefixes.Any(prefix => request.Path.Value!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Refuses writes with 403 <c>demo_read_only</c> before any endpoint runs.</summary>
    public static IApplicationBuilder UseDemoReadOnly(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (IsBlockedWrite(context.Request))
            {
                await Results.Problem(
                        title: "This is a read-only demo. Run your own instance to import texts and save words.",
                        statusCode: StatusCodes.Status403Forbidden,
                        extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.DemoReadOnly })
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });

    /// <summary>Answers only from storage: reached on a cache miss, it fails, which the API turns into 503.</summary>
    public sealed class StoredOnlyExplanations : IExplanationProvider
    {
        public async IAsyncEnumerable<ExplanationStreamItem> StreamAsync(ExplanationRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            throw new ExplanationProviderException("The demo only serves pre-generated explanations.");
#pragma warning disable CS0162 // An iterator needs a yield.
            yield break;
#pragma warning restore CS0162
        }
    }

    /// <inheritdoc cref="StoredOnlyExplanations"/>
    public sealed class StoredOnlySpeech(string name) : ITextToSpeechProvider
    {
        /// <summary>The warm-up provider's name, so the clip keys computed in the demo match the stored clips.</summary>
        public string Name => name;

        public Task<SpeechResult> SynthesizeAsync(SpeechRequest request, CancellationToken ct) =>
            throw new SpeechProviderException("The demo only serves pre-generated audio.");
    }
}
