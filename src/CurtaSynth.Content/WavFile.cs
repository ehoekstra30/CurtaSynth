using System.Buffers.Binary;
using System.Text;

namespace CurtaSynth.Content;

/// <summary>Decoded audio, mixed down to mono.</summary>
public sealed record WavData(float[] Samples, int SampleRate, int? FrameSize);

/// <summary>
/// Minimal RIFF/WAVE reader and writer: PCM 8/16/24/32-bit, float 32/64, WAVE_FORMAT_EXTENSIBLE.
/// Also reads Serum's "clm " chunk (wavetable frame size).
/// </summary>
public static class WavFile
{
    public static WavData Read(string path) => Read(File.ReadAllBytes(path));

    public static WavData Read(byte[] bytes)
    {
        var (interleaved, channels, rate, frameSize) = Parse(bytes);
        int frames = interleaved.Length / channels;
        var mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++) sum += interleaved[f * channels + c];
            mono[f] = sum / channels;
        }
        return new WavData(mono, rate, frameSize);
    }

    /// <summary>All channels, interleaved.</summary>
    public static (float[] Interleaved, int Channels, int SampleRate) ReadInterleaved(byte[] bytes)
    {
        var (interleaved, channels, rate, _) = Parse(bytes);
        return (interleaved, channels, rate);
    }

    private static (float[] Interleaved, int Channels, int SampleRate, int? FrameSize) Parse(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.Length < 12 || Encoding.ASCII.GetString(span[..4]) != "RIFF" || Encoding.ASCII.GetString(span[8..12]) != "WAVE")
            throw new InvalidDataException("Not a RIFF/WAVE file.");

        int format = 0, channels = 0, rate = 0, bits = 0;
        int? frameSize = null;
        ReadOnlySpan<byte> data = default;
        bool haveData = false;

        int pos = 12;
        while (pos + 8 <= span.Length)
        {
            string id = Encoding.ASCII.GetString(span.Slice(pos, 4));
            int size = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(pos + 4, 4));
            int body = pos + 8;
            int available = Math.Min(size, span.Length - body);
            if (size < 0 || available < 0) break;

            switch (id)
            {
                case "fmt ":
                    format = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body, 2));
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 2, 2));
                    rate = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(body + 4, 4));
                    bits = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 14, 2));
                    if (format == 0xFFFE && size >= 26) // extensible: real format is the sub-format GUID's first 2 bytes
                        format = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 24, 2));
                    break;
                case "data":
                    data = span.Slice(body, available);
                    haveData = true;
                    break;
                case "clm ":
                    // Serum: "<!>2048 ..." — frame size follows the marker.
                    string text = Encoding.ASCII.GetString(span.Slice(body, available));
                    if (text.StartsWith("<!>"))
                    {
                        string digits = new(text[3..].TakeWhile(char.IsDigit).ToArray());
                        if (int.TryParse(digits, out int fs) && fs > 0) frameSize = fs;
                    }
                    break;
            }
            pos = body + size + (size & 1); // chunks are word-aligned
        }

        if (!haveData || channels <= 0 || rate <= 0) throw new InvalidDataException("Missing fmt or data chunk.");

        int bytesPerSample = bits / 8;
        if (bytesPerSample <= 0) throw new InvalidDataException("Unsupported bit depth.");
        int count = data.Length / bytesPerSample / channels * channels;
        var samples = new float[count];
        for (int i = 0; i < count; i++)
            samples[i] = Decode(data.Slice(i * bytesPerSample, bytesPerSample), format, bits);
        return (samples, channels, rate, frameSize);
    }

    private static float Decode(ReadOnlySpan<byte> b, int format, int bits) => (format, bits) switch
    {
        (1, 8) => (b[0] - 128) / 128f,
        (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(b) / 32768f,
        (1, 24) => ((b[0] << 8 | b[1] << 16 | b[2] << 24) >> 8) / 8388608f,
        (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(b) / 2147483648f,
        (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(b),
        (3, 64) => (float)BinaryPrimitives.ReadDoubleLittleEndian(b),
        _ => throw new InvalidDataException($"Unsupported WAV encoding (format {format}, {bits} bit)."),
    };

    /// <summary>Writes mono 32-bit float WAV.</summary>
    public static void WriteMonoFloat(string path, ReadOnlySpan<float> samples, int sampleRate) =>
        WriteFloat(path, samples, 1, sampleRate);

    /// <summary>Writes interleaved 32-bit float WAV with any channel count.</summary>
    public static void WriteFloat(string path, ReadOnlySpan<float> interleaved, int channels, int sampleRate)
    {
        using var s = File.Create(path);
        Span<byte> h = stackalloc byte[44];
        int dataBytes = interleaved.Length * 4;
        Encoding.ASCII.GetBytes("RIFF", h);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..], 36 + dataBytes);
        Encoding.ASCII.GetBytes("WAVEfmt ", h[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(h[20..], 3);       // IEEE float
        BinaryPrimitives.WriteInt16LittleEndian(h[22..], (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], sampleRate * 4 * channels);
        BinaryPrimitives.WriteInt16LittleEndian(h[32..], (short)(4 * channels));
        BinaryPrimitives.WriteInt16LittleEndian(h[34..], 32);
        Encoding.ASCII.GetBytes("data", h[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(h[40..], dataBytes);
        s.Write(h);
        Span<byte> buf = stackalloc byte[4];
        foreach (float v in interleaved)
        {
            BinaryPrimitives.WriteSingleLittleEndian(buf, v);
            s.Write(buf);
        }
    }
}
