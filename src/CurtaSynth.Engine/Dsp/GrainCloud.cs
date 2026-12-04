using CurtaSynth.Content;
using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>Shared granular patch settings.</summary>
internal struct GrainSettings
{
    public float Size;        // seconds
    public float Density;     // grains per second
    public float Spray;       // 0..1 of the source
    public float Scan;        // play-position speed, 1 = real time
    public float PitchRandom; // cents
    public float Shape;       // 0 = Hann .. 1 = nearly square
}

/// <summary>
/// One voice's grain cloud. Grains are short windowed reads from the source, spawned at
/// <see cref="GrainSettings.Density"/> per second (with jitter, so dense clouds don't buzz).
/// They start at the play position plus random spray, and are pitched by the played note
/// relative to the source's root. Allocated once per voice; never allocates while playing.
/// </summary>
internal sealed class GrainCloud(uint seed)
{
    private struct Grain
    {
        public bool Active;
        public double Pos;   // source samples
        public double Rate;  // source samples per output sample
        public int Age, Length;
        public float Window;  // last window value, for the display
        public float GainL, GainR;
    }

    private readonly Grain[] _grains = new Grain[GrainMonitor.MaxGrains];
    private Rng _rng = new(seed);
    private double _untilNext;
    private double _scan; // 0..1 offset added to the play position

    public void Start(bool reset)
    {
        _untilNext = 0; // first grain right away
        if (!reset) return;
        _scan = 0;
        for (int i = 0; i < _grains.Length; i++) _grains[i].Active = false;
    }

    /// <param name="pitchRatio">Played note frequency / source root frequency.</param>
    /// <param name="position">Per-sample play position 0..1.</param>
    /// <param name="positionOffset">Added to the play position (modulation).</param>
    /// <param name="pan">Centre of the cloud, −1..1.</param>
    /// <param name="spread">0..1: how far each grain is randomly placed from the centre.</param>
    public void Render(in GrainSettings s, SampleSource? source, double pitchRatio, ReadOnlySpan<float> position,
        float positionOffset, float pan, float spread, int sampleRate, Span<float> left, Span<float> right)
    {
        if (source is null || source.Data.Length < 2)
        {
            left.Clear();
            right.Clear();
            return;
        }

        float[] data = source.Data;
        int len = data.Length;
        double rateScale = source.SampleRate / (double)sampleRate;
        int grainLength = Math.Max(16, (int)(s.Size * sampleRate));
        double interval = sampleRate / Math.Max(0.1f, s.Density);
        float gain = 1f / MathF.Sqrt(MathF.Max(1f, s.Density * s.Size)); // keep loudness steady as grains overlap
        float taper = 1f - 0.9f * Math.Clamp(s.Shape, 0f, 1f);
        double scanStep = s.Scan * rateScale / len;

        for (int i = 0; i < left.Length; i++)
        {
            _scan += scanStep;
            _scan -= Math.Floor(_scan);

            if (--_untilNext <= 0)
            {
                Spawn(s, position[i] + positionOffset, len, rateScale * pitchRatio, grainLength, pan, spread);
                _untilNext += interval * (0.75 + 0.5 * _rng.NextFloat());
            }

            float sumL = 0, sumR = 0;
            for (int g = 0; g < _grains.Length; g++)
            {
                ref Grain grain = ref _grains[g];
                if (!grain.Active) continue;

                float w = Window(grain.Age / (float)grain.Length, taper);
                grain.Window = w;
                int idx = (int)grain.Pos;
                float frac = (float)(grain.Pos - idx);
                float a = data[idx], b = data[idx + 1 < len ? idx + 1 : 0];
                float v = (a + (b - a) * frac) * w;
                sumL += v * grain.GainL;
                sumR += v * grain.GainR;

                grain.Pos += grain.Rate;
                if (grain.Pos >= len) grain.Pos -= len;
                if (++grain.Age >= grain.Length) grain.Active = false;
            }
            left[i] = sumL * gain;
            right[i] = sumR * gain;
        }
    }

    private void Spawn(in GrainSettings s, float position, int len, double rate, int length, float pan, float spread)
    {
        for (int g = 0; g < _grains.Length; g++)
        {
            ref Grain grain = ref _grains[g];
            if (grain.Active) continue;

            double start = position + _scan + s.Spray * 0.5 * _rng.NextBipolar();
            start -= Math.Floor(start);
            grain.Active = true;
            grain.Pos = Math.Min(start * len, len - 1);
            grain.Rate = rate * Math.Pow(2, s.PitchRandom * _rng.NextBipolar() / 1200.0);
            grain.Age = 0;
            grain.Length = length;
            grain.Window = 0;
            (grain.GainL, grain.GainR) = Panning.Gains(pan + spread * _rng.NextBipolar());
            return;
        }
        // All slots busy: drop this grain rather than steal one mid-window (which would click).
    }

    /// <summary>Tukey window: <paramref name="taper"/> = 1 is a Hann window, smaller values flatten the top.</summary>
    private static float Window(float t, float taper)
    {
        float edge = taper * 0.5f;
        if (t < edge) return 0.5f * (1f - SineTable.CosPi(t / edge));
        if (t > 1f - edge) return 0.5f * (1f - SineTable.CosPi((1f - t) / edge));
        return 1f;
    }

    /// <summary>Active grains for the display: position 0..1 in the source and current window level.</summary>
    public int Snapshot(int sourceLength, Span<float> positions, Span<float> amplitudes)
    {
        int n = 0;
        for (int g = 0; g < _grains.Length && n < positions.Length; g++)
        {
            if (!_grains[g].Active) continue;
            positions[n] = sourceLength > 0 ? (float)(_grains[g].Pos / sourceLength) : 0f;
            amplitudes[n] = _grains[g].Window;
            n++;
        }
        return n;
    }
}
