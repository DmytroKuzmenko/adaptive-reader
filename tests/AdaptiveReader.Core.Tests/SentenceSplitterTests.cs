using AdaptiveReader.Core.Library;

namespace AdaptiveReader.Core.Tests;

public class SentenceSplitterTests
{
    // Expected sentences are separated by '|' in the tables below.
    private static void AssertSplit(DocumentLanguage language, string input, string expected)
    {
        var actual = SentenceSplitter.Split(input, language);

        Assert.Equal(expected.Split('|'), actual);
    }

    [Theory]
    [InlineData("Hello world. How are you?", "Hello world.|How are you?")]
    [InlineData("Wow! Really? Yes.", "Wow!|Really?|Yes.")]
    [InlineData("No punctuation here", "No punctuation here")]
    [InlineData("Mr. Smith left. He came back.", "Mr. Smith left.|He came back.")]
    [InlineData("Dr. Jones and Mrs. Brown met Ms. Green.", "Dr. Jones and Mrs. Brown met Ms. Green.")]
    [InlineData("Bring fruit, e.g. Apples are fine.", "Bring fruit, e.g. Apples are fine.")]
    [InlineData("That is, i.e. Paris, a big city.", "That is, i.e. Paris, a big city.")]
    [InlineData("We bought apples, pears, etc. Then we left.", "We bought apples, pears, etc. Then we left.")]
    [InlineData("It was Ali vs. Frazier again. Great fight.", "It was Ali vs. Frazier again.|Great fight.")]
    [InlineData("It costs 3.5 dollars. That is cheap.", "It costs 3.5 dollars.|That is cheap.")]
    [InlineData("This is version 3.14. Next.", "This is version 3.14.|Next.")]
    [InlineData("J. R. R. Tolkien wrote it. People read it.", "J. R. R. Tolkien wrote it.|People read it.")]
    [InlineData("\"Stop!\" he said. \"Why?\" she asked.", "\"Stop!\" he said.|\"Why?\" she asked.")]
    [InlineData("\"Go home.\" He left.", "\"Go home.\"|He left.")]
    [InlineData("'Go away.' She sighed.", "'Go away.'|She sighed.")]
    [InlineData("He left (quickly.) Then he slept.", "He left (quickly.)|Then he slept.")]
    [InlineData("Really?! Yes.", "Really?!|Yes.")]
    [InlineData("Wait... Then he left.", "Wait...|Then he left.")]
    [InlineData("He paused… Then he spoke.", "He paused…|Then he spoke.")]
    [InlineData("He paused… then he spoke.", "He paused… then he spoke.")]
    [InlineData("He said hi. then he left.", "He said hi. then he left.")]
    [InlineData("Who is he? he asked.", "Who is he? he asked.")]
    [InlineData("He left at noon. 5 people stayed.", "He left at noon.|5 people stayed.")]
    [InlineData("It happened in 12345. Then it ended.", "It happened in 12345.|Then it ended.")]
    // Documented cost of having no parser (MVP_SPEC S3): a period after a 1-4 digit token or an initial is never a boundary.
    [InlineData("There were 12. Then it rained.", "There were 12. Then it rained.")]
    [InlineData("It was 1999. Then 2000 came.", "It was 1999. Then 2000 came.")]
    [InlineData("This is Plan B. Then we rest.", "This is Plan B. Then we rest.")]
    public void Splits_english(string input, string expected) =>
        AssertSplit(DocumentLanguage.En, input, expected);

    [Theory]
    [InlineData("Das ist gut. Wirklich gut.", "Das ist gut.|Wirklich gut.")]
    [InlineData("Dr. Müller kam. Er blieb.", "Dr. Müller kam.|Er blieb.")]
    [InlineData("Fr. Meier kam. Hr. Schulz ging.", "Fr. Meier kam.|Hr. Schulz ging.")]
    [InlineData("Er kam am 3. Oktober. Es regnete.", "Er kam am 3. Oktober.|Es regnete.")]
    [InlineData("Am 3. Oktober feierten wir. Es war schön.", "Am 3. Oktober feierten wir.|Es war schön.")]
    [InlineData("Haus Nr. 7 liegt hier. Es ist alt.", "Haus Nr. 7 liegt hier.|Es ist alt.")]
    [InlineData("Das kostet ca. 20 Euro. Das ist viel.", "Das kostet ca. 20 Euro.|Das ist viel.")]
    [InlineData("Wir brauchen Äpfel, Birnen usw. Dann gehen wir.", "Wir brauchen Äpfel, Birnen usw. Dann gehen wir.")]
    [InlineData("Es gibt Tiere, z. B. Hunde und Katzen. Sie sind süß.", "Es gibt Tiere, z. B. Hunde und Katzen.|Sie sind süß.")]
    [InlineData("Es gibt Tiere, z. B. Hunde und Katzen.", "Es gibt Tiere, z. B. Hunde und Katzen.")]
    [InlineData("Er kommt evtl. Morgen früh. Wir warten.", "Er kommt evtl. Morgen früh.|Wir warten.")]
    [InlineData("„Komm!“, sagte er.", "„Komm!“, sagte er.")]
    [InlineData("„Komm her!“ Er lief los.", "„Komm her!“|Er lief los.")]
    [InlineData("»Komm!« Er lief.", "»Komm!«|Er lief.")]
    [InlineData("„Wer ist da?“ fragte sie. „Ich bin es.“", "„Wer ist da?“ fragte sie.|„Ich bin es.“")]
    [InlineData("Er zögerte… Dann sprach er.", "Er zögerte…|Dann sprach er.")]
    [InlineData("Das war es. Über uns flog ein Vogel.", "Das war es.|Über uns flog ein Vogel.")]
    [InlineData("Der Preis liegt bei 3,5 Euro. Das ist günstig.", "Der Preis liegt bei 3,5 Euro.|Das ist günstig.")]
    public void Splits_german(string input, string expected) =>
        AssertSplit(DocumentLanguage.De, input, expected);

    [Fact]
    public void Abbreviation_lists_are_language_specific()
    {
        // "Mr." is only an abbreviation in English; in German it is an ordinary word ending a sentence.
        Assert.Equal(new[] { "Das war Mr.", "Smith." }, SentenceSplitter.Split("Das war Mr. Smith.", DocumentLanguage.De));
        Assert.Equal(new[] { "Das war Mr. Smith." }, SentenceSplitter.Split("Das war Mr. Smith.", DocumentLanguage.En));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t ")]
    public void Blank_input_has_no_sentences(string input)
    {
        Assert.Empty(SentenceSplitter.Split(input, DocumentLanguage.En));
    }

    [Fact]
    public void Whitespace_and_line_breaks_inside_the_paragraph_are_canonicalised()
    {
        var sentences = SentenceSplitter.Split("Hello.   World\nis   big.", DocumentLanguage.En);

        Assert.Equal(new[] { "Hello.", "World is big." }, sentences);
    }

    [Fact]
    public void A_long_paragraph_without_terminal_punctuation_is_one_sentence()
    {
        var text = string.Join(' ', Enumerable.Repeat("word", 5000));

        Assert.Equal(new[] { text }, SentenceSplitter.Split(text, DocumentLanguage.En));
    }

    // Losslessness (MVP_SPEC S3): joining the sentences with single spaces reproduces the canonical paragraph.

    private static readonly string[] FuzzTokens =
    [
        "Hello", "world", "Er", "sie", "Äpfel", "Über", "12", "3.", "3.5", "1999.", "J.", "A.", "Dr.", "Mr.", "Mrs.",
        "z. B.", "bzw.", "usw.", "etc.", "e.g.", "i.e.", "ca.", "Nr.", ".", "..", "...", "…", "!", "?", "?!", "\"",
        "„", "“", "”", "’", "'", "(", ")", "[", "]", "«", "»", ",", ";", "-", " ",
    ];

    private static readonly string[] FuzzSeparators = [" ", " ", " ", "  ", "\n", "\t", " \r\n ", string.Empty];

    [Theory]
    [InlineData(DocumentLanguage.De)]
    [InlineData(DocumentLanguage.En)]
    public void Is_lossless_for_generated_paragraphs(DocumentLanguage language)
    {
        var random = new Random(20261104);

        for (var iteration = 0; iteration < 3000; iteration++)
        {
            var parts = new List<string>();
            var tokenCount = random.Next(0, 40);
            for (var i = 0; i < tokenCount; i++)
            {
                parts.Add(FuzzTokens[random.Next(FuzzTokens.Length)]);
                parts.Add(FuzzSeparators[random.Next(FuzzSeparators.Length)]);
            }

            var paragraph = string.Concat(parts);
            AssertLossless(paragraph, language);
        }
    }

    [Theory]
    [InlineData(DocumentLanguage.En, "Mr. Smith left. \"Stop!\" he said. \"Why?\" It was 3.5 km. Wait... Then he left. J. R. R. Tolkien.")]
    [InlineData(DocumentLanguage.De, "Dr. Müller kam am 3. Oktober. „Komm!“, sagte er. „Wer?“ Z. B. Hunde usw. Dann… ging er.")]
    public void Is_lossless_for_realistic_paragraphs(DocumentLanguage language, string paragraph)
    {
        AssertLossless(paragraph, language);
    }

    private static void AssertLossless(string paragraph, DocumentLanguage language)
    {
        var canonical = TextNormalizer.CollapseWhitespace(paragraph);
        var sentences = SentenceSplitter.Split(paragraph, language);

        Assert.Equal(canonical, string.Join(' ', sentences));
        Assert.Equal(canonical.Length == 0, sentences.Count == 0);
        foreach (var sentence in sentences)
        {
            Assert.NotEmpty(sentence);
            Assert.Equal(sentence.Trim(), sentence);
            Assert.DoesNotContain("  ", sentence);
            Assert.DoesNotContain('\n', sentence);
            Assert.DoesNotContain('\r', sentence);
        }
    }
}
