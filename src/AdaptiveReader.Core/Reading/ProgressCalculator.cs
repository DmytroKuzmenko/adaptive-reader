namespace AdaptiveReader.Core.Reading;

public static class ProgressCalculator
{
    /// <summary>
    /// <c>floor(100 * (sentences in earlier sections + sentence order + 1) / total sentences)</c> (MVP_SPEC S8).
    /// The last sentence of a document gives 100. Out-of-range input is clamped to 0..100.
    /// </summary>
    public static int Percent(int sentencesInEarlierSections, int sentenceOrder, int totalSentences)
    {
        if (totalSentences <= 0)
        {
            return 0;
        }

        var position = (long)sentencesInEarlierSections + sentenceOrder + 1;
        var percent = (int)(100L * position / totalSentences);
        return Math.Clamp(percent, 0, 100);
    }
}
