using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Providers.Explanations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// The real provider adapter (MVP_SPEC S12, ARCHITECTURE §6.1): attempts, retry rules, timeout, parsing, and the
/// request the OpenAI client sends. No network: a scripted <see cref="IChatClient"/> or a stub HTTP handler.
/// </summary>
public class ExplanationProviderTests
{
    private const string ValidJson = """{"headword":"gehen","partOfSpeech":"verb","meaningInContext":"went","translation":"шёл","targetLanguageExplanation":null,"grammarNote":null}""";

    private static readonly ExplanationRequest Request = new(
        DocumentLanguage.De,
        "ru",
        ExplanationKind.Word,
        "ging",
        new ExplanationContext("Es war spät.", "Er ging nach Hause.", null),
        ExplanationPrompts.Version);

    private static ExplanationOptions Options(int timeoutSeconds = 30) =>
        new() { Type = "OpenAI", ApiKey = "test-key", Model = "gpt-fixture-2026", TimeoutSeconds = timeoutSeconds };

    private static async Task<List<ExplanationStreamItem>> RunAsync(IChatClient chat, ExplanationOptions? options = null)
    {
        var provider = new ChatClientExplanationProvider(chat, options ?? Options(), NullLogger<ChatClientExplanationProvider>.Instance);
        var items = new List<ExplanationStreamItem>();
        await foreach (var item in provider.StreamAsync(Request, CancellationToken.None))
        {
            items.Add(item);
        }

        return items;
    }

    [Fact]
    public async Task A_valid_stream_yields_chunks_and_one_result_with_model_and_usage()
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Answer(ValidJson, model: "gpt-fixture-2026-01", inputTokens: 200, outputTokens: 60));

        var items = await RunAsync(chat);

        Assert.Equal(ValidJson, string.Concat(items.OfType<ExplanationStreamItem.Chunk>().Select(c => c.Text)));
        var result = Assert.IsType<ExplanationStreamItem.Completed>(items[^1]).Result;
        Assert.Equal(("openai", "gpt-fixture-2026-01", 200, 60), (result.Provider, result.Model, result.InputTokens, result.OutputTokens));
        Assert.Equal("gehen", result.Content.Headword);
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task The_request_carries_the_prompt_the_schema_and_the_output_cap()
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Answer(ValidJson));

        await RunAsync(chat);

        var (messages, options) = Assert.Single(chat.Calls);
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Contains("German", messages[0].Text);
        Assert.Contains("Russian", messages[0].Text);
        Assert.Contains("Selection (word): ging", messages[1].Text);
        Assert.Contains("Previous sentence: Es war spät.", messages[1].Text);
        Assert.Equal(ExplanationPrompts.MaxOutputTokens, options!.MaxOutputTokens);
        Assert.IsType<ChatResponseFormatJson>(options.ResponseFormat);
        Assert.Equal("gpt-fixture-2026", options.ModelId);
    }

    [Fact]
    public async Task Invalid_output_is_retried_once_after_a_reset()
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Answer("""{"headword":"gehen"}"""), ScriptedChatClient.Answer(ValidJson));

        var items = await RunAsync(chat);

        Assert.Equal(2, chat.Calls.Count);
        Assert.Single(items.OfType<ExplanationStreamItem.Reset>());
        Assert.IsType<ExplanationStreamItem.Completed>(items[^1]);
    }

    [Fact]
    public async Task Two_invalid_outputs_fail_after_exactly_two_attempts()
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Answer("nope"), ScriptedChatClient.Answer("still nope"), ScriptedChatClient.Answer(ValidJson));

        await Assert.ThrowsAsync<ExplanationProviderException>(() => RunAsync(chat));
        Assert.Equal(2, chat.Calls.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task A_transient_failure_is_retried(HttpStatusCode status)
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Fail(new HttpRequestException("boom", null, status)), ScriptedChatClient.Answer(ValidJson));

        var items = await RunAsync(chat);

        Assert.Equal(2, chat.Calls.Count);
        Assert.IsType<ExplanationStreamItem.Completed>(items[^1]);
    }

    [Fact]
    public async Task A_failure_after_partial_output_is_retried_with_a_reset()
    {
        var chat = new ScriptedChatClient(
            ScriptedChatClient.Answer("""{"headword":"geh""", failAfter: new HttpRequestException("reset by peer")),
            ScriptedChatClient.Answer(ValidJson));

        var items = await RunAsync(chat);

        var reset = items.FindIndex(i => i is ExplanationStreamItem.Reset);
        Assert.True(reset > 0, "the partial output comes before the reset");
        Assert.IsType<ExplanationStreamItem.Completed>(items[^1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task A_non_transient_failure_is_not_retried(HttpStatusCode status)
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Fail(new HttpRequestException("no", null, status)), ScriptedChatClient.Answer(ValidJson));

        await Assert.ThrowsAsync<ExplanationProviderException>(() => RunAsync(chat));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task An_attempt_that_exceeds_the_timeout_is_abandoned_and_retried()
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Hang(), ScriptedChatClient.Answer(ValidJson));

        var items = await RunAsync(chat, Options(timeoutSeconds: 1));

        Assert.Equal(2, chat.Calls.Count);
        Assert.IsType<ExplanationStreamItem.Completed>(items[^1]);
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_retried()
    {
        var chat = new ScriptedChatClient(ScriptedChatClient.Hang(), ScriptedChatClient.Answer(ValidJson));
        var provider = new ChatClientExplanationProvider(chat, Options(), NullLogger<ChatClientExplanationProvider>.Instance);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in provider.StreamAsync(Request, cancel.Token))
            {
            }
        });
        Assert.Single(chat.Calls);
    }

    // --- The OpenAI client over a stub HTTP handler ----------------------------------------------------------------

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static HttpResponseMessage Sse(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };

    [Fact]
    public async Task The_openai_client_sends_a_streaming_json_schema_request_and_the_recorded_stream_parses()
    {
        var handler = new StubHandler(_ => Sse(Fixture("openai-explanation-stream.txt")));
        var chat = OpenAIChatClientFactory.Create(Options(), new HttpClient(handler));

        var items = await RunAsync(chat);

        var result = Assert.IsType<ExplanationStreamItem.Completed>(items[^1]).Result;
        Assert.Equal(new ExplanationContent("ging", "gehen", "verb", "шёл, направлялся", "шёл", "Er bewegte sich zu Fuß.", "Präteritum von gehen"), result.Content);
        Assert.Equal(("gpt-fixture-2026", 214, 61), (result.Model, result.InputTokens, result.OutputTokens));

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.openai.com/v1/chat/completions", request.Uri.ToString());
        Assert.Equal("Bearer test-key", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        var root = body.RootElement;
        Assert.Equal("gpt-fixture-2026", root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("stream").GetBoolean());
        Assert.Equal("json_schema", root.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal("explanation", root.GetProperty("response_format").GetProperty("json_schema").GetProperty("name").GetString());
        var maxTokens = root.TryGetProperty("max_completion_tokens", out var m) ? m : root.GetProperty("max_tokens");
        Assert.Equal(ExplanationPrompts.MaxOutputTokens, maxTokens.GetInt32());
        Assert.Equal("system", root.GetProperty("messages")[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task The_sdk_retry_policy_is_off_so_a_429_costs_exactly_two_requests()
    {
        var handler = new StubHandler(n => n == 1
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"error":{"message":"slow down"}}""") }
            : Sse(Fixture("openai-explanation-stream.txt")));
        var chat = OpenAIChatClientFactory.Create(Options(), new HttpClient(handler));

        var items = await RunAsync(chat);

        Assert.Equal(2, handler.Requests.Count);
        Assert.IsType<ExplanationStreamItem.Completed>(items[^1]);
    }

    [Fact]
    public async Task A_400_from_openai_is_one_request_and_a_provider_failure()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":{"message":"bad"}}""") });
        var chat = OpenAIChatClientFactory.Create(Options(), new HttpClient(handler));

        await Assert.ThrowsAsync<ExplanationProviderException>(() => RunAsync(chat));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_configured_base_url_replaces_the_openai_endpoint()
    {
        var handler = new StubHandler(_ => Sse(Fixture("openai-explanation-stream.txt")));
        var options = Options();
        options.BaseUrl = "https://proxy.example.test/v1";
        var chat = OpenAIChatClientFactory.Create(options, new HttpClient(handler));

        await RunAsync(chat);

        Assert.Equal("https://proxy.example.test/v1/chat/completions", Assert.Single(handler.Requests).Uri.ToString());
    }

    [Fact]
    public async Task Model_calls_emit_genai_spans_without_prompt_text()
    {
        var spans = new List<System.Diagnostics.Activity>();
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == OpenAIChatClientFactory.TelemetrySourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => { lock (spans) { spans.Add(activity); } },
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var chat = OpenAIChatClientFactory.Create(Options(), new HttpClient(new StubHandler(_ => Sse(Fixture("openai-explanation-stream.txt")))));

        await RunAsync(chat);

        var span = Assert.Single(spans);
        Assert.Equal("chat", span.GetTagItem("gen_ai.operation.name"));
        Assert.Equal("gpt-fixture-2026", span.GetTagItem("gen_ai.request.model"));
        Assert.Equal(214, Convert.ToInt32(span.GetTagItem("gen_ai.usage.input_tokens"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.DoesNotContain(span.Tags, t => t.Value?.Contains("Er ging nach Hause", StringComparison.Ordinal) == true);
    }

    // --- OpenRouter (DECISIONS D19) ----------------------------------------------------------------------------------

    private static ExplanationOptions OpenRouterOptions(bool zdr = false) =>
        new() { Type = "OpenRouter", ApiKey = "or-key", Model = "deepseek/deepseek-v4.1-flash-1214", ZeroDataRetention = zdr };

    [Fact]
    public async Task OpenRouter_requests_go_to_openrouter_with_routing_preferences_and_the_schema()
    {
        var handler = new StubHandler(_ => Sse(Fixture("openrouter-explanation-stream.txt")));
        var chat = OpenAIChatClientFactory.Create(OpenRouterOptions(), new HttpClient(handler));

        await RunAsync(chat, OpenRouterOptions());

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", request.Uri.ToString());
        Assert.Equal("Bearer or-key", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        var root = body.RootElement;
        Assert.Equal("deepseek/deepseek-v4.1-flash-1214", root.GetProperty("model").GetString());
        Assert.Equal("json_schema", root.GetProperty("response_format").GetProperty("type").GetString());
        var provider = root.GetProperty("provider");
        Assert.True(provider.GetProperty("require_parameters").GetBoolean());
        Assert.Equal("deny", provider.GetProperty("data_collection").GetString());
        Assert.False(provider.TryGetProperty("zdr", out _));
        Assert.False(provider.TryGetProperty("max_price", out _));
    }

    [Fact]
    public async Task A_price_ceiling_is_sent_when_an_evaluation_sets_one()
    {
        var handler = new StubHandler(_ => Sse(Fixture("openrouter-explanation-stream.txt")));
        var price = new ModelPrice { InputPerMillionTokens = 0.15m, OutputPerMillionTokens = 0.60m };

        await RunAsync(OpenAIChatClientFactory.Create(OpenRouterOptions(), new HttpClient(handler), price), OpenRouterOptions());

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        var maxPrice = body.RootElement.GetProperty("provider").GetProperty("max_price");
        Assert.Equal((0.15m, 0.60m), (maxPrice.GetProperty("prompt").GetDecimal(), maxPrice.GetProperty("completion").GetDecimal()));
    }

    [Fact]
    public async Task Zero_data_retention_is_requested_when_configured()
    {
        var handler = new StubHandler(_ => Sse(Fixture("openrouter-explanation-stream.txt")));

        await RunAsync(OpenAIChatClientFactory.Create(OpenRouterOptions(zdr: true), new HttpClient(handler)), OpenRouterOptions(zdr: true));

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.True(body.RootElement.GetProperty("provider").GetProperty("zdr").GetBoolean());
    }

    [Fact]
    public async Task The_cost_openrouter_reports_is_part_of_the_result()
    {
        var chat = OpenAIChatClientFactory.Create(OpenRouterOptions(), new HttpClient(new StubHandler(_ => Sse(Fixture("openrouter-explanation-stream.txt")))));

        var items = await RunAsync(chat, OpenRouterOptions());

        var result = Assert.IsType<ExplanationStreamItem.Completed>(items[^1]).Result;
        Assert.Equal(("openrouter", "deepseek/deepseek-v4.1-flash-1214", 0.0000875m), (result.Provider, result.Model, result.CostUsd));
    }

    [Fact]
    public async Task Openai_reports_no_cost_so_the_price_table_decides()
    {
        var chat = OpenAIChatClientFactory.Create(Options(), new HttpClient(new StubHandler(_ => Sse(Fixture("openai-explanation-stream.txt")))));

        var items = await RunAsync(chat);

        Assert.Null(Assert.IsType<ExplanationStreamItem.Completed>(items[^1]).Result.CostUsd);
    }

    private sealed record CapturedRequest(Uri Uri, string? Authorization, string Body);

    private sealed class StubHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new CapturedRequest(request.RequestUri!, request.Headers.Authorization?.ToString(), body));
            return respond(Requests.Count);
        }
    }

    /// <summary>An <see cref="IChatClient"/> that plays one scripted answer per call.</summary>
    private sealed class ScriptedChatClient(params Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>[] attempts) : IChatClient
    {
        private int _next;

        public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

        public static Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> Answer(
            string json,
            string model = "gpt-fixture-2026",
            int inputTokens = 10,
            int outputTokens = 20,
            Exception? failAfter = null) => ct => Stream(json, model, inputTokens, outputTokens, failAfter, ct);

        public static Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> Fail(Exception exception) =>
            _ => Throwing(exception);

        public static Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> Hang() => Hanging;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken ct = default)
        {
            Calls.Add((messages.ToList(), options));
            return attempts[_next++](ct);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> Stream(
            string json,
            string model,
            int inputTokens,
            int outputTokens,
            Exception? failAfter,
            [EnumeratorCancellation] CancellationToken ct)
        {
            for (var at = 0; at < json.Length; at += 16)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, json.Substring(at, Math.Min(16, json.Length - at))) { ModelId = model };
            }

            if (failAfter is not null)
            {
                throw failAfter;
            }

            yield return new ChatResponseUpdate
            {
                ModelId = model,
                Contents = [new UsageContent(new UsageDetails { InputTokenCount = inputTokens, OutputTokenCount = outputTokens })],
            };
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> Throwing(Exception exception)
        {
            await Task.Yield();
            throw exception;
#pragma warning disable CS0162 // An iterator needs a yield.
            yield break;
#pragma warning restore CS0162
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> Hanging([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            yield break;
        }
    }
}
