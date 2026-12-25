using System.ClientModel;
using System.ClientModel.Primitives;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace AdaptiveReader.Providers.Explanations;

/// <summary>Builds the <see cref="IChatClient"/> for OpenRouter or OpenAI (both speak the OpenAI API).</summary>
public static class OpenAIChatClientFactory
{
    /// <summary>The ActivitySource and Meter name of the model-call telemetry.</summary>
    public const string TelemetrySourceName = "AdaptiveReader.AI.Chat";

    /// <param name="httpClient">Only for tests: a client with a stub handler.</param>
    /// <param name="maxPrice">OpenRouter only: never route to an endpoint above this price.</param>
    public static IChatClient Create(ExplanationOptions options, HttpClient? httpClient = null, ModelPrice? maxPrice = null)
    {
        var clientOptions = new OpenAIClientOptions
        {
            // Retries belong to ChatClientExplanationProvider alone, so retry loops cannot multiply calls (S12).
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            // The provider cancels each attempt itself; this only stops a hung connection behind that.
            NetworkTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds + 10),
        };

        var baseUrl = !string.IsNullOrWhiteSpace(options.BaseUrl) ? options.BaseUrl : options.IsOpenRouter ? OpenRouter.DefaultBaseUrl : null;
        if (baseUrl is not null)
        {
            clientOptions.Endpoint = new Uri(baseUrl);
        }

        if (options.IsOpenRouter)
        {
            clientOptions.AddPolicy(new OpenRouter.RoutingPolicy(options.ZeroDataRetention, maxPrice), PipelinePosition.PerCall);
        }

        if (httpClient is not null)
        {
            clientOptions.Transport = new HttpClientPipelineTransport(httpClient);
        }

        var key = options.ApiKey ?? throw new InvalidOperationException("Providers:Explanation:ApiKey is required.");
        var model = options.Model ?? throw new InvalidOperationException("Providers:Explanation:Model is required.");
        // GenAI semantic-convention spans and metrics for every model call (D16). Prompt and output text are not
        // recorded (EnableSensitiveData stays false).
        return new ChatClient(model, new ApiKeyCredential(key), clientOptions)
            .AsIChatClient()
            .AsBuilder()
            .UseOpenTelemetry(sourceName: TelemetrySourceName)
            .Build();
    }
}
