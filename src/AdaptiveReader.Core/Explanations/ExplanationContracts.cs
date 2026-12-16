using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Explanations;

public enum ExplanationKind
{
    Word,
    Phrase,
    Sentence,
}

/// <summary>The structured explanation of MVP_SPEC S12. Field order is the display order.</summary>
public sealed record ExplanationContent(
    string SelectedText,
    string? Headword,
    string? PartOfSpeech,
    string MeaningInContext,
    string Translation,
    string? TargetLanguageExplanation,
    string? GrammarNote);

/// <summary>What the provider needs, in domain terms. The context is already capped (S12).</summary>
public sealed record ExplanationRequest(
    DocumentLanguage TargetLanguage,
    string ExplanationLanguage,
    ExplanationKind Kind,
    string SelectedText,
    ExplanationContext Context,
    string PromptVersion);

/// <param name="CostUsd">The cost the provider reported for this call, when it reports one (OpenRouter does).</param>
public sealed record ExplanationResult(
    ExplanationContent Content,
    string Provider,
    string Model,
    int? InputTokens,
    int? OutputTokens,
    decimal? CostUsd = null);

/// <summary>What a provider stream yields: raw output, a restart marker, and finally one validated result.</summary>
public abstract record ExplanationStreamItem
{
    private ExplanationStreamItem()
    {
    }

    /// <summary>A piece of raw model output (JSON text as it is generated).</summary>
    public sealed record Chunk(string Text) : ExplanationStreamItem;

    /// <summary>The first attempt failed; output so far is void and a second attempt starts.</summary>
    public sealed record Reset : ExplanationStreamItem;

    /// <summary>The validated result. Always the last item of a successful stream.</summary>
    public sealed record Completed(ExplanationResult Result) : ExplanationStreamItem;
}

/// <summary>
/// The provider boundary (ARCHITECTURE §6.1). One real implementation in <c>Providers</c>, a fake in Core.
/// The implementation owns retries: at most two attempts of the whole operation, each streamed; a second attempt
/// is announced with <see cref="ExplanationStreamItem.Reset"/>.
/// </summary>
public interface IExplanationProvider
{
    /// <exception cref="ExplanationProviderException">Both attempts failed, or a non-transient failure occurred.</exception>
    IAsyncEnumerable<ExplanationStreamItem> StreamAsync(ExplanationRequest request, CancellationToken ct);
}

public sealed class ExplanationProviderException(string message, Exception? inner = null) : Exception(message, inner);
