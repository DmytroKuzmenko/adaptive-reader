using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Speech;
using Microsoft.Extensions.Logging;

namespace AdaptiveReader.Providers.Speech;

/// <summary>
/// Soniox text-to-speech over its REST API (DECISIONS D19): <c>POST /tts</c> returns the audio in the body. There is
/// no .NET SDK, so this is a plain <see cref="HttpClient"/> adapter. It owns the resilience policy of MVP_SPEC S13:
/// at most two attempts with a per-attempt timeout, a second one only after a transient failure.
/// </summary>
public sealed class SonioxSpeechProvider(HttpClient http, SpeechOptions options, ILogger<SonioxSpeechProvider> logger) : ITextToSpeechProvider
{
    public const string DefaultBaseUrl = "https://tts-rt.soniox.com";
    public const int MaxAttempts = 2;
    public const string ProviderName = "soniox";

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string Name => ProviderName;

    public async Task<SpeechResult> SynthesizeAsync(SpeechRequest request, CancellationToken ct)
    {
        var body = new SonioxRequest(options.Model, request.Language.ToCode(), request.Voice, "mp3", request.Text);
        string? lastFailure = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(options.BaseUrl ?? DefaultBaseUrl), "/tts"))
                {
                    Content = JsonContent.Create(body, options: Json),
                };
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
                using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    var audio = await response.Content.ReadAsByteArrayAsync(timeout.Token);
                    var contentType = response.Content.Headers.ContentType?.MediaType;
                    if (audio.Length > 0 && contentType == "audio/mpeg")
                    {
                        return new SpeechResult(audio, contentType, ProviderName, options.Model, request.Voice);
                    }

                    // A 200 without audio is not something a second attempt is likely to fix.
                    throw new SpeechProviderException($"Soniox returned {audio.Length} bytes of '{contentType}' instead of MP3.");
                }

                var error = await ReadErrorAsync(response, timeout.Token);
                if (!IsTransient(response.StatusCode))
                {
                    logger.LogError("Soniox rejected the request: {Status} {ErrorType} {ErrorMessage}", (int)response.StatusCode, error.Type, error.Message);
                    throw new SpeechProviderException($"Soniox rejected the request ({(int)response.StatusCode} {error.Type}).");
                }

                lastFailure = $"{(int)response.StatusCode} {error.Type}";
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lastFailure = $"no answer within {options.TimeoutSeconds} s";
            }
            catch (HttpRequestException ex)
            {
                lastFailure = ex.Message;
            }

            logger.LogWarning("Speech attempt {Attempt} of {MaxAttempts} failed: {Reason}", attempt, MaxAttempts, lastFailure);
        }

        throw new SpeechProviderException($"No audio after {MaxAttempts} attempts: {lastFailure}.");
    }

    /// <summary>Soniox marks 408, 429, 500, and 503 as retryable; 400, 401, 402 (balance), and 403 are not.</summary>
    public static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;

    private static async Task<(string? Type, string? Message)> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<SonioxError>(ct);
            return (error?.ErrorType, error?.ErrorMessage);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return (null, null);
        }
    }

    private sealed record SonioxRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("language")] string Language,
        [property: JsonPropertyName("voice")] string Voice,
        [property: JsonPropertyName("audio_format")] string AudioFormat,
        [property: JsonPropertyName("text")] string Text);

    private sealed record SonioxError(
        [property: JsonPropertyName("error_type")] string? ErrorType,
        [property: JsonPropertyName("error_message")] string? ErrorMessage);
}
