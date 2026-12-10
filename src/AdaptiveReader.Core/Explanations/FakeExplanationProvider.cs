using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AdaptiveReader.Core.Explanations;

/// <summary>
/// Deterministic stand-in for development without an API key and for every test (ARCHITECTURE §6.1). It echoes the
/// input and streams its JSON in small chunks, so the streaming UI can be exercised.
/// </summary>
public sealed class FakeExplanationProvider : IExplanationProvider
{
    public const string ProviderName = "fake";
    public const string ModelName = "fake-explainer";

    /// <summary>Calls so far; tests assert that cached requests do not reach the provider.</summary>
    public int Calls => _calls;

    private int _calls;

    public async IAsyncEnumerable<ExplanationStreamItem> StreamAsync(
        ExplanationRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        var isSentence = request.Kind == ExplanationKind.Sentence;
        var json = JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["headword"] = isSentence ? null : request.SelectedText,
            ["partOfSpeech"] = isSentence ? null : "fake",
            ["meaningInContext"] = $"[fake] meaning of “{request.SelectedText}” in {request.ExplanationLanguage}",
            ["translation"] = $"[fake] {request.SelectedText}",
            ["targetLanguageExplanation"] = null,
            ["grammarNote"] = null,
        });

        for (var at = 0; at < json.Length; at += 24)
        {
            ct.ThrowIfCancellationRequested();
            yield return new ExplanationStreamItem.Chunk(json.Substring(at, Math.Min(24, json.Length - at)));
            await Task.Yield();
        }

        var content = ExplanationContentParser.TryParse(json, request.Kind, request.SelectedText)
            ?? throw new ExplanationProviderException("The fake produced invalid output.");
        yield return new ExplanationStreamItem.Completed(
            new ExplanationResult(content, ProviderName, ModelName, InputTokens: json.Length / 4, OutputTokens: json.Length / 4));
    }
}
