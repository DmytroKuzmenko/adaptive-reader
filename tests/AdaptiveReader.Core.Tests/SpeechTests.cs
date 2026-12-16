using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Speech;

namespace AdaptiveReader.Core.Tests;

/// <summary>MVP_SPEC S13: clip identity, and the fake's audio.</summary>
public class SpeechCacheKeyTests
{
    private static string Key(string text, string provider = "soniox", string voice = "Anna", DocumentLanguage language = DocumentLanguage.De) =>
        SpeechCacheKey.Compute(provider, voice, language, text);

    [Fact]
    public void Whitespace_variants_are_one_clip() =>
        Assert.Equal(Key("guten Tag"), Key("  guten \t\n Tag "));

    [Fact]
    public void Casing_variants_are_different_clips() =>
        Assert.NotEqual(Key("IT"), Key("it"));

    [Fact]
    public void Provider_voice_and_language_are_part_of_the_key()
    {
        var keys = new[] { Key("Hallo"), Key("Hallo", provider: "fake"), Key("Hallo", voice: "Max"), Key("Hallo", language: DocumentLanguage.En) };

        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.All(keys, k => Assert.Equal(64, k.Length));
    }
}

public class FakeTextToSpeechProviderTests
{
    [Fact]
    public async Task The_fake_returns_mpeg_audio_frames()
    {
        var result = await new FakeTextToSpeechProvider().SynthesizeAsync(new SpeechRequest(DocumentLanguage.De, "Hallo", "default"), CancellationToken.None);

        Assert.Equal("audio/mpeg", result.ContentType);
        Assert.Equal(4170, result.Audio.Length);
        for (var at = 0; at < result.Audio.Length; at += 417)
        {
            Assert.Equal([0xFF, 0xFB, 0x90, 0x00], result.Audio[at..(at + 4)]);
        }
    }
}
