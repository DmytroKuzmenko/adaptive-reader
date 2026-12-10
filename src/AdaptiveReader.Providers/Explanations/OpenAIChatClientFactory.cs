using System.ClientModel;
using System.ClientModel.Primitives;
using AdaptiveReader.Core.Explanations;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace AdaptiveReader.Providers.Explanations;

/// <summary>Builds the <see cref="IChatClient"/> for the configured backend. Ollama is reached through its OpenAI-compatible API.</summary>
public static class OpenAIChatClientFactory
{
    public const string DefaultOllamaUrl = "http://localhost:11434/v1";

    /// <param name="httpClient">Only for tests: a client with a stub handler.</param>
    public static IChatClient Create(ExplanationOptions options, HttpClient? httpClient = null)
    {
        var isOllama = string.Equals(options.Type, "Ollama", StringComparison.OrdinalIgnoreCase);
        var clientOptions = new OpenAIClientOptions
        {
            // Retries belong to ChatClientExplanationProvider alone, so retry loops cannot multiply calls (S12).
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            // The provider cancels each attempt itself; this only stops a hung connection behind that.
            NetworkTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds + 10),
        };

        var baseUrl = options.BaseUrl ?? (isOllama ? DefaultOllamaUrl : null);
        if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            clientOptions.Endpoint = new Uri(baseUrl);
        }

        if (httpClient is not null)
        {
            clientOptions.Transport = new HttpClientPipelineTransport(httpClient);
        }

        // Ollama ignores the key, but the client requires one.
        var key = isOllama ? "ollama" : options.ApiKey ?? throw new InvalidOperationException("Providers:Explanation:ApiKey is required.");
        var model = options.Model ?? throw new InvalidOperationException("Providers:Explanation:Model is required.");
        return new ChatClient(model, new ApiKeyCredential(key), clientOptions).AsIChatClient();
    }
}
