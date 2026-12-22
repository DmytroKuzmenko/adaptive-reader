using System.ClientModel;
using System.ClientModel.Primitives;
using AdaptiveReader.Core.Explanations;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace AdaptiveReader.Providers.Explanations;

/// <summary>Builds the OpenAI <see cref="IChatClient"/> for the explanation adapter.</summary>
public static class OpenAIChatClientFactory
{
    /// <param name="httpClient">Only for tests: a client with a stub handler.</param>
    public static IChatClient Create(ExplanationOptions options, HttpClient? httpClient = null)
    {
        var clientOptions = new OpenAIClientOptions
        {
            // Retries belong to ChatClientExplanationProvider alone, so retry loops cannot multiply calls (S12).
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            // The provider cancels each attempt itself; this only stops a hung connection behind that.
            NetworkTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds + 10),
        };

        if (!string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            clientOptions.Endpoint = new Uri(options.BaseUrl);
        }

        if (httpClient is not null)
        {
            clientOptions.Transport = new HttpClientPipelineTransport(httpClient);
        }

        var key = options.ApiKey ?? throw new InvalidOperationException("Providers:Explanation:ApiKey is required.");
        var model = options.Model ?? throw new InvalidOperationException("Providers:Explanation:Model is required.");
        return new ChatClient(model, new ApiKeyCredential(key), clientOptions).AsIChatClient();
    }
}
