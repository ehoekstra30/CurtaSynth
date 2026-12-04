using CurtaSynth.Content;

namespace CurtaSynth.Engine.Dsp;

/// <summary>
/// Plays a <see cref="Wavetable"/>: picks the band-limited level for the note's pitch, reads
/// two neighbouring frames with linear interpolation and crossfades between them by position.
/// </summary>
internal static class WavetableOscillator
{
    /// <param name="position">Per-sample table position 0..1.</param>
    /// <param name="offset">Added to every position (modulation), result clamped to 0..1.</param>
    public static void Render(ref double phase, Wavetable table, ReadOnlySpan<float> position, float offset, double inc, Span<float> output)
    {
        int level = Wavetable.LevelFor(inc);
        int size = Wavetable.LevelSize(level);
        int lastFrame = table.FrameCount - 1;

        for (int i = 0; i < output.Length; i++)
        {
            float pos = Math.Clamp(position[i] + offset, 0f, 1f) * lastFrame;
            int f0 = (int)pos;
            int f1 = Math.Min(f0 + 1, lastFrame);
            float morph = pos - f0;

            double x = phase * size;
            int idx = (int)x;
            float frac = (float)(x - idx);

            float[] a = table.Level(f0, level);
            float sa = a[idx] + (a[idx + 1] - a[idx]) * frac;
            float[] b = table.Level(f1, level);
            float sb = b[idx] + (b[idx + 1] - b[idx]) * frac;
            output[i] = sa + (sb - sa) * morph;

            phase += inc;
            if (phase >= 1) phase -= 1;
        }
    }
}
