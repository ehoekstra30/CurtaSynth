using System.Runtime.InteropServices;
using CurtaSynth.Content;

namespace CurtaSynth.Audio;

/// <summary>WAV, FLAC and MP3 decoding through miniaudio's built-in decoders (native/curtaaudio).</summary>
public sealed unsafe partial class MiniaudioDecoder : IAudioDecoder
{
    private const string Lib = "curtaaudio";

    public IReadOnlyCollection<string> Extensions { get; } = [".wav", ".flac", ".mp3"];

    public DecodedAudio Decode(string path)
    {
        uint channels, rate;
        ulong frames;
        float* pcm = ca_decode_file(path, &channels, &rate, &frames);
        if (pcm == null) throw new InvalidDataException($"Can't decode {Path.GetFileName(path)}.");
        try
        {
            long count = checked((long)frames * channels);
            var samples = new float[count];
            new ReadOnlySpan<float>(pcm, (int)count).CopyTo(samples);
            return new DecodedAudio(samples, (int)channels, (int)rate);
        }
        finally
        {
            ca_free(pcm);
        }
    }

    /// <summary>True if the native library can be loaded (otherwise stay with the managed WAV decoder).</summary>
    public static bool IsAvailable()
    {
        try
        {
            ca_free(null);
            return true;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial float* ca_decode_file(string path, uint* channels, uint* rate, ulong* frames);

    [LibraryImport(Lib)]
    private static partial void ca_free(void* p);
}
