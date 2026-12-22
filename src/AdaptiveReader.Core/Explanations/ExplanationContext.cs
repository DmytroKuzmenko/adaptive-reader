namespace AdaptiveReader.Core.Explanations;

/// <summary>The text sent with a selection: the sentence and, when they fit, its neighbours (MVP_SPEC S12).</summary>
public sealed record ExplanationContext(string? Previous, string Sentence, string? Next)
{
    public const int MaxLength = 2000;

    /// <summary>The stored and logged form: the parts joined with single spaces.</summary>
    public string Text => string.Join(' ', new[] { Previous, Sentence, Next }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>
    /// Caps the context at <see cref="MaxLength"/> characters: the next sentence is dropped first, then the previous
    /// one, then the sentence itself is cut to a window around the selection.
    /// </summary>
    public static ExplanationContext Build(string? previous, string sentence, string? next, string selectedText)
    {
        var context = new ExplanationContext(previous, sentence, next);
        if (context.Text.Length > MaxLength)
        {
            context = context with { Next = null };
        }

        if (context.Text.Length > MaxLength)
        {
            context = context with { Previous = null };
        }

        if (sentence.Length > MaxLength)
        {
            var at = Math.Max(0, sentence.IndexOf(selectedText, StringComparison.Ordinal));
            var center = at + (selectedText.Length / 2);
            var start = Math.Clamp(center - (MaxLength / 2), 0, sentence.Length - MaxLength);
            context = context with { Sentence = sentence.Substring(start, MaxLength) };
        }

        return context;
    }
}
