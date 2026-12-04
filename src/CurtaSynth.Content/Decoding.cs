namespace CurtaSynth.Content;

/// <summary>Decoded audio: interleaved float samples at the file's own channel count and rate.</summary>
public sealed record DecodedAudio(float[] Interleaved, int Channels, int SampleRate)
{
    public int Frames => Interleaved.Length / Math.Max(1, Channels);
}

/// <summary>Turns audio files into samples. The host may add better decoders (FLAC, MP3); WAV always works.</summary>
public interface IAudioDecoder
{
    /// <summary>File extensions handled, lower case with the dot (".wav").</summary>
    IReadOnlyCollection<string> Extensions { get; }

    /// <exception cref="InvalidDataException">The file couldn't be decoded.</exception>
    DecodedAudio Decode(string path);
}

/// <summary>Built-in, dependency-free WAV decoder (PCM and float; see <see cref="WavFile"/>).</summary>
public sealed class WavDecoder : IAudioDecoder
{
    public IReadOnlyCollection<string> Extensions { get; } = [".wav"];

    public DecodedAudio Decode(string path)
    {
        // WavFile mixes to mono; keep the channels instead.
        var (interleaved, channels, rate) = WavFile.ReadInterleaved(File.ReadAllBytes(path));
        return new DecodedAudio(interleaved, channels, rate);
    }
}

/// <summary>Picks a decoder by extension; later decoders win (so the host's can replace WAV).</summary>
public sealed class Decoders(IEnumerable<IAudioDecoder> decoders)
{
    private readonly IAudioDecoder[] _all = [.. decoders];

    public static Decoders Default { get; } = new([new WavDecoder()]);

    public IReadOnlySet<string> Extensions => _all.SelectMany(d => d.Extensions).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool CanDecode(string path) => For(path) is not null;

    public IAudioDecoder? For(string path)
    {
        string ext = System.IO.Path.GetExtension(path);
        return _all.LastOrDefault(d => d.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase));
    }

    public DecodedAudio Decode(string path) =>
        (For(path) ?? throw new InvalidDataException($"No decoder for {System.IO.Path.GetExtension(path)}")).Decode(path);
}
