namespace CurtaSynth.Content;

/// <summary>
/// Audio ready for playback. Immutable once created.
/// - <see cref="Data"/>: a mono mix, used by granular.
/// - <see cref="Left"/> / <see cref="Right"/>: kept for stereo files, used by the sampler and preview.
/// </summary>
public sealed partial class SampleSource
{
    public const int OverviewBuckets = 512;

    /// <summary>Default root: samples are pitched as if recorded at middle C unless the name says otherwise.</summary>
    public const int DefaultRootNote = 60;

    /// <summary>Kept for granular, which always treats its source as recorded at middle C.</summary>
    public const int RootNote = DefaultRootNote;

    public SampleSource(string name, float[] data, int sampleRate, float[]? left = null, float[]? right = null)
    {
        Name = name;
        Data = data;
        SampleRate = sampleRate;
        Left = left;
        Right = right;
        Root = ParseRoot(name) ?? DefaultRootNote;
        Overview = new float[OverviewBuckets];
        if (data.Length == 0) return;
        for (int b = 0; b < OverviewBuckets; b++)
        {
            int start = (int)((long)b * data.Length / OverviewBuckets);
            int end = Math.Max(start + 1, (int)((long)(b + 1) * data.Length / OverviewBuckets));
            float peak = 0;
            for (int i = start; i < end && i < data.Length; i++) peak = MathF.Max(peak, MathF.Abs(data[i]));
            Overview[b] = peak;
        }
    }

    /// <summary>From decoded audio: mono mix plus, for stereo files, both channels (more than two: first two).</summary>
    public static SampleSource FromDecoded(string name, DecodedAudio audio, double maxSeconds = double.MaxValue)
    {
        int ch = Math.Max(1, audio.Channels);
        int frames = (int)Math.Min(audio.Frames, maxSeconds * audio.SampleRate);
        var mono = new float[frames];
        float[]? left = ch >= 2 ? new float[frames] : null, right = ch >= 2 ? new float[frames] : null;
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < ch; c++) sum += audio.Interleaved[f * ch + c];
            mono[f] = sum / ch;
            if (left is not null)
            {
                left[f] = audio.Interleaved[f * ch];
                right![f] = audio.Interleaved[f * ch + 1];
            }
        }
        return new SampleSource(name, mono, audio.SampleRate, left, right);
    }

    public string Name { get; }
    public float[] Data { get; }
    public float[]? Left { get; }
    public float[]? Right { get; }
    public bool IsStereo => Left is not null;

    /// <summary>
    /// The note this sample sounds at when played back unchanged: parsed from the name's last
    /// note-like word (renders are named "PATCH D3"), else middle C.
    /// </summary>
    public int Root { get; }

    /// <summary>"INIT D3" → 50, "INIT D#3 2" → 51, "cicadas" → null.</summary>
    public static int? ParseRoot(string name)
    {
        string[] words = name.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = words.Length - 1; i >= Math.Max(0, words.Length - 2); i--)
        {
            var m = NoteRegex().Match(words[i]);
            if (!m.Success) continue;
            int pc = "C D EF G A B".IndexOf(m.Groups[1].Value[0]);
            if (m.Groups[2].Success) pc++;
            return Math.Clamp((int.Parse(m.Groups[3].Value) + 1) * 12 + pc, 0, 127);
        }
        return null;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^([A-G])(#)?(-?\d)$")]
    private static partial System.Text.RegularExpressions.Regex NoteRegex();
    public int SampleRate { get; }
    public double Seconds => Data.Length / (double)SampleRate;

    /// <summary>Peak level per bucket, for waveform displays.</summary>
    public float[] Overview { get; }
}
