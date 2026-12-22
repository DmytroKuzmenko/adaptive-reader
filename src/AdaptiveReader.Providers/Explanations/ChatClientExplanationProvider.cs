using System.ClientModel;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AdaptiveReader.Core.Explanations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace AdaptiveReader.Providers.Explanations;

/// <summary>
/// The real explanation provider over <see cref="IChatClient"/> (DECISIONS D15, D18, D19): paid models through
/// OpenRouter, or OpenAI directly. It owns the resilience policy of MVP_SPEC S12:
/// at most two attempts of the whole operation (request, streamed response, structured-output validation), each with
/// its own timeout; a second attempt only after a transient failure or invalid output.
/// </summary>
public sealed class ChatClientExplanationProvider(
    IChatClient chat,
    ExplanationOptions options,
    ILogger<ChatClientExplanationProvider> logger) : IExplanationProvider
{
    public const int MaxAttempts = 2;

    private static readonly JsonElement Schema = JsonDocument.Parse(ExplanationPrompts.JsonSchema).RootElement.Clone();

    private string ProviderName => options.Type.ToLowerInvariant();

    public async IAsyncEnumerable<ExplanationStreamItem> StreamAsync(
        ExplanationRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, ExplanationPrompts.System(request)),
            new(ChatRole.User, ExplanationPrompts.User(request)),
        };
        var chatOptions = new ChatOptions
        {
            ModelId = options.Model,
            MaxOutputTokens = ExplanationPrompts.MaxOutputTokens,
            Temperature = 0.2f,
            ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema, "explanation", "A contextual explanation of a selection."),
        };

        string? lastFailure = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                yield return new ExplanationStreamItem.Reset();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

            var output = new StringBuilder();
            string? model = null;
            UsageDetails? usage = null;
            decimal? cost = null;
            Exception? failure = null;

            await using (var updates = chat.GetStreamingResponseAsync(messages, chatOptions, timeout.Token).GetAsyncEnumerator(timeout.Token))
            {
                while (true)
                {
                    ChatResponseUpdate update;
                    try
                    {
                        if (!await updates.MoveNextAsync())
                        {
                            break;
                        }

                        update = updates.Current;
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        failure = new TimeoutException($"No complete answer within {options.TimeoutSeconds} s.");
                        break;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (!IsTransient(ex))
                        {
                            logger.LogError(ex, "Explanation request failed permanently (attempt {Attempt})", attempt);
                            throw new ExplanationProviderException("The explanation provider rejected the request.", ex);
                        }

                        failure = ex;
                        break;
                    }

                    model ??= update.ModelId;
                    cost = OpenRouter.ReportedCost(update.RawRepresentation) ?? cost;
                    foreach (var content in update.Contents)
                    {
                        if (content is UsageContent usageContent)
                        {
                            usage = usageContent.Details;
                        }
                    }

                    if (!string.IsNullOrEmpty(update.Text))
                    {
                        output.Append(update.Text);
                        yield return new ExplanationStreamItem.Chunk(update.Text);
                    }
                }
            }

            if (failure is null)
            {
                var content = ExplanationContentParser.TryParse(output.ToString(), request.Kind, request.SelectedText);
                if (content is not null)
                {
                    yield return new ExplanationStreamItem.Completed(new ExplanationResult(
                        content,
                        ProviderName,
                        model ?? options.Model ?? "unknown",
                        ToInt(usage?.InputTokenCount),
                        ToInt(usage?.OutputTokenCount),
                        cost));
                    yield break;
                }

                lastFailure = "invalid structured output";
            }
            else
            {
                lastFailure = failure.Message;
            }

            logger.LogWarning(
                failure,
                "Explanation attempt {Attempt} of {MaxAttempts} failed: {Reason}",
                attempt,
                MaxAttempts,
                lastFailure);
        }

        throw new ExplanationProviderException($"No valid explanation after {MaxAttempts} attempts: {lastFailure}.");
    }

    /// <summary>Timeouts, network errors, 408, 429, and 5xx are worth a second attempt; anything else is not.</summary>
    public static bool IsTransient(Exception exception) => exception switch
    {
        TimeoutException or IOException => true,
        HttpRequestException http => http.StatusCode is null || IsTransientStatus((int)http.StatusCode),
        ClientResultException client => client.Status == 0 || IsTransientStatus(client.Status),
        _ => exception.InnerException is { } inner && IsTransient(inner),
    };

    private static bool IsTransientStatus(int status) =>
        status is (int)HttpStatusCode.RequestTimeout or (int)HttpStatusCode.TooManyRequests or >= 500;

    private static int? ToInt(long? value) => value is null ? null : (int)Math.Min(value.Value, int.MaxValue);
}
