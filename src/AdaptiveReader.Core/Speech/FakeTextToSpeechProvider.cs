namespace AdaptiveReader.Core.Speech;

/// <summary>
/// Deterministic stand-in for development and tests (ARCHITECTURE §6.2): a short, valid, silent MP3, so the Listen
/// flow works in a browser without a key.
/// </summary>
public sealed class FakeTextToSpeechProvider : ITextToSpeechProvider
{
    public const string ProviderName = "fake";
    public const string ModelName = "fake-tts";

    /// <summary>Calls so far; tests assert that cached clips do not reach the provider.</summary>
    public int Calls => _calls;

    private int _calls;

    public string Name => ProviderName;

    public Task<SpeechResult> SynthesizeAsync(SpeechRequest request, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(new SpeechResult(SilentMp3.Value, "audio/mpeg", ProviderName, ModelName, request.Voice));
    }

    /// <summary>
    /// Ten MPEG-1 Layer III frames (128 kbit/s, 44.1 kHz, stereo) with zeroed side information: about a quarter of a
    /// second of silence that browsers decode.
    /// </summary>
    public static readonly Lazy<byte[]> SilentMp3 = new(() =>
    {
        const int frameLength = 417; // 144 × 128000 / 44100, no padding
        var data = new byte[frameLength * 10];
        for (var frame = 0; frame < 10; frame++)
        {
            var at = frame * frameLength;
            data[at] = 0xFF;
            data[at + 1] = 0xFB; // MPEG-1, Layer III, no CRC
            data[at + 2] = 0x90; // 128 kbit/s, 44.1 kHz, no padding
            data[at + 3] = 0x00; // stereo
        }

        return data;
    });
}
