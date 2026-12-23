using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Phaser: a chain of first-order all-pass stages swept by an LFO, mixed back with the dry signal
/// to make moving notches. DEPTH widens the sweep (FREQ up by 0.5–5.5 octaves), FEEDBACK
/// sharpens the notches. WIDTH is the right channel's LFO offset, up to half a cycle.
/// Coefficients are updated every 16 samples.
/// </summary>
internal sealed class Phaser(int sampleRate)
{
    public const int MaxStages = 12;
    private const int Update = 16;

    private readonly float[] _stateL = new float[MaxStages], _stateR = new float[MaxStages];
    private float _lastL, _lastR, _coefL, _coefR;
    private double _phase;

    public float Rate = 0.3f, Depth = 0.6f, Feedback = 0.5f, Mix;
    /// <summary>Bottom of the sweep in Hz, and 0..1.</summary>
    public float Freq = EngineDefaults.PhaserFreq, Width = EngineDefaults.PhaserWidth;
    public int Stages = 6;

    public void Process(Span<float> left, Span<float> right)
    {
        int stages = Math.Clamp(Stages, 2, MaxStages);
        double inc = Math.Clamp(Rate, 0.01f, 20f) / sampleRate;
        float octaves = 0.5f + 5f * Math.Clamp(Depth, 0f, 1f);
        float fb = Math.Clamp(Feedback, 0f, 0.9f);
        float wet = 0.5f * Math.Clamp(Mix, 0f, 1f), dry = 1f - wet;
        double offset = 0.5 * Math.Clamp(Width, 0f, 1f);

        for (int i = 0; i < left.Length; i++)
        {
            if (i % Update == 0)
            {
                _coefL = Coefficient(_phase, octaves);
                _coefR = Coefficient(_phase + offset, octaves);
            }
            _phase += inc;
            if (_phase >= 1) _phase -= 1;

            float xl = left[i] + fb * _lastL, xr = right[i] + fb * _lastR;
            for (int s = 0; s < stages; s++)
            {
                float yl = _coefL * xl + _stateL[s];
                _stateL[s] = xl - _coefL * yl;
                xl = yl;
                float yr = _coefR * xr + _stateR[s];
                _stateR[s] = xr - _coefR * yr;
                xr = yr;
            }
            _lastL = xl;
            _lastR = xr;
            left[i] = left[i] * dry + xl * wet;
            right[i] = right[i] * dry + xr * wet;
        }
    }

    private float Coefficient(double phase, float octaves)
    {
        float m = 0.5f + 0.5f * SineTable.Sin(phase);
        float hz = MathF.Min(Math.Clamp(Freq, 20f, 5000f) * MathF.Pow(2f, octaves * m), 0.45f * sampleRate);
        float t = MathF.Tan(MathF.PI * hz / sampleRate);
        return (t - 1f) / (t + 1f);
    }
}
