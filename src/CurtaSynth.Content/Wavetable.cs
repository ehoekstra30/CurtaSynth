namespace CurtaSynth.Content;

/// <summary>
/// A wavetable: a sequence of single-cycle frames, each pre-rendered at several band limits
/// ("mip levels") so any note can be played without aliasing.
/// - Level L keeps harmonics 1..<see cref="MaxHarmonics"/>(L) = 1024 >> L.
/// - Higher levels are stored at smaller sizes (4 samples per harmonic, minimum 64), which
///   keeps a 256-frame table around 6.5 MB.
/// Every level array has one extra guard sample (a copy of sample 0) so playback can
/// interpolate without wrapping.
/// </summary>
public sealed class Wavetable
{
    public const int FrameSize = 2048;
    public const int MipLevels = 11; // 1024 harmonics down to 1
    public const int MaxFrames = 256;

    private readonly float[][] _levels; // [frame * MipLevels + level]

    private Wavetable(string name, int frameCount, float[][] levels)
    {
        Name = name;
        FrameCount = frameCount;
        _levels = levels;
    }

    public string Name { get; }
    public int FrameCount { get; }

    public static int MaxHarmonics(int level) => 1024 >> level;

    /// <summary>Table length of a level, not counting the guard sample.</summary>
    public static int LevelSize(int level) => Math.Clamp(4 * MaxHarmonics(level), 64, FrameSize);

    /// <summary>Band-limited data for one frame at one level (length = LevelSize + 1 guard).</summary>
    public float[] Level(int frame, int level) => _levels[frame * MipLevels + level];

    /// <summary>
    /// Lowest level (= brightest) whose harmonics all stay below Nyquist for a phase increment
    /// of <paramref name="cyclesPerSample"/> (frequency / sample rate).
    /// </summary>
    public static int LevelFor(double cyclesPerSample)
    {
        double maxHarmonics = 0.5 / Math.Max(cyclesPerSample, 1e-9);
        int level = 0;
        while (level < MipLevels - 1 && MaxHarmonics(level) > maxHarmonics) level++;
        return level;
    }

    /// <summary>Builds a table from raw single-cycle frames of <see cref="FrameSize"/> samples each.</summary>
    public static Wavetable FromFrames(string name, IReadOnlyList<float[]> frames)
    {
        if (frames.Count == 0) throw new ArgumentException("No frames.", nameof(frames));
        int count = Math.Min(frames.Count, MaxFrames);
        var levels = new float[count * MipLevels][];
        var re = new double[FrameSize];
        var im = new double[FrameSize];
        var lre = new double[FrameSize];
        var lim = new double[FrameSize];

        for (int f = 0; f < count; f++)
        {
            float[] src = frames[f];
            if (src.Length != FrameSize) throw new ArgumentException($"Frame {f} is not {FrameSize} samples.");
            for (int i = 0; i < FrameSize; i++) { re[i] = src[i]; im[i] = 0; }
            Fft.Transform(re, im, inverse: false);

            for (int level = 0; level < MipLevels; level++)
            {
                int size = LevelSize(level);
                int harmonics = Math.Min(MaxHarmonics(level), size / 2 - 1);
                Span<double> r = lre.AsSpan(0, size), m = lim.AsSpan(0, size);
                r.Clear(); m.Clear();
                for (int k = 1; k <= harmonics; k++) // bin 0 (DC) dropped
                {
                    r[k] = re[k]; m[k] = im[k];
                    r[size - k] = re[k]; m[size - k] = -im[k];
                }
                Fft.Transform(r, m, inverse: true);

                var table = new float[size + 1];
                for (int i = 0; i < size; i++) table[i] = (float)(r[i] / FrameSize);
                table[size] = table[0];
                levels[f * MipLevels + level] = table;
            }
        }

        // Normalize the whole table (not per frame) so morphing doesn't pump the level.
        float peak = 0;
        for (int f = 0; f < count; f++)
            foreach (float v in levels[f * MipLevels]) peak = MathF.Max(peak, MathF.Abs(v));
        if (peak > 1e-6f)
            foreach (float[] t in levels)
                for (int i = 0; i < t.Length; i++) t[i] /= peak;

        return new Wavetable(name, count, levels);
    }

    /// <summary>
    /// Builds a table from a decoded WAV: Serum-style frames (frame size from its "clm " chunk,
    /// else 2048), or a single cycle of any length resampled to one frame.
    /// </summary>
    public static Wavetable FromWav(string name, WavData wav)
    {
        float[] s = wav.Samples;
        int frameSize = wav.FrameSize ?? FrameSize;
        if (s.Length < frameSize) return FromFrames(name, [Resample(s)]);

        int count = Math.Min(s.Length / frameSize, MaxFrames);
        var frames = new List<float[]>(count);
        for (int f = 0; f < count; f++)
        {
            var frame = s.AsSpan(f * frameSize, frameSize).ToArray();
            frames.Add(frameSize == FrameSize ? frame : Resample(frame));
        }
        return FromFrames(name, frames);
    }

    private static float[] Resample(float[] cycle)
    {
        var frame = new float[FrameSize];
        if (cycle.Length == 0) return frame;
        for (int i = 0; i < FrameSize; i++)
        {
            double pos = (double)i * cycle.Length / FrameSize;
            int a = (int)pos;
            float t = (float)(pos - a);
            frame[i] = cycle[a] + (cycle[(a + 1) % cycle.Length] - cycle[a]) * t;
        }
        return frame;
    }
}
