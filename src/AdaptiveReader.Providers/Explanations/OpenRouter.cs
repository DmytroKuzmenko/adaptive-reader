using System.ClientModel;
using System.ClientModel.Primitives;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AdaptiveReader.Core.Usage;
using OpenAI.Chat;

namespace AdaptiveReader.Providers.Explanations;

/// <summary>
/// OpenRouter specifics on top of its OpenAI-compatible API (DECISIONS D19): routing preferences added to every
/// request, and the cost it reports in <c>usage.cost</c>.
/// </summary>
public static class OpenRouter
{
    public const string DefaultBaseUrl = "https://openrouter.ai/api/v1";

    /// <summary>
    /// Adds <c>provider</c> preferences to each request body: only providers that support every parameter we send
    /// (so <c>json_schema</c> is never silently ignored), never providers that collect or train on the data, and
    /// optionally only zero-data-retention endpoints.
    /// </summary>
    /// <param name="maxPrice">When set, OpenRouter refuses endpoints above it (USD per million tokens); evaluations use it.</param>
    public sealed class RoutingPolicy(bool zeroDataRetention, ModelPrice? maxPrice = null) : PipelinePolicy
    {
        public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
        {
            AddPreferences(message);
            ProcessNext(message, pipeline, currentIndex);
        }

        public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
        {
            AddPreferences(message);
            await ProcessNextAsync(message, pipeline, currentIndex).ConfigureAwait(false);
        }

        private void AddPreferences(PipelineMessage message)
        {
            if (message.Request.Content is not { } content)
            {
                return;
            }

            using var buffer = new MemoryStream();
            content.WriteTo(buffer);
            if (JsonNode.Parse(buffer.ToArray()) is not JsonObject body)
            {
                return;
            }

            var provider = new JsonObject
            {
                ["require_parameters"] = true,
                ["data_collection"] = "deny",
            };
            if (zeroDataRetention)
            {
                provider["zdr"] = true;
            }

            if (maxPrice is not null)
            {
                provider["max_price"] = new JsonObject
                {
                    ["prompt"] = maxPrice.InputPerMillionTokens,
                    ["completion"] = maxPrice.OutputPerMillionTokens,
                };
            }

            body["provider"] = provider;
            message.Request.Content = BinaryContent.Create(BinaryData.FromString(body.ToJsonString()));
        }
    }

    /// <summary>
    /// The USD cost OpenRouter reports in <c>usage.cost</c> (1 credit = 1 USD), read from the raw OpenAI SDK object
    /// behind a streamed update or a response; null when absent (other providers, or no usage in this update).
    /// </summary>
    public static decimal? ReportedCost(object? rawRepresentation)
    {
        var usage = rawRepresentation switch
        {
            StreamingChatCompletionUpdate update => update.Usage,
            ChatCompletion completion => completion.Usage,
            _ => null,
        };
        if (usage is null)
        {
            return null;
        }

        // The SDK keeps fields it does not model; serialising the usage object returns them with the rest.
        using var json = JsonDocument.Parse(ModelReaderWriter.Write(usage).ToString());
        return json.RootElement.TryGetProperty("cost", out var cost) && cost.ValueKind == JsonValueKind.Number
            ? decimal.Parse(cost.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture)
            : null;
    }
}
