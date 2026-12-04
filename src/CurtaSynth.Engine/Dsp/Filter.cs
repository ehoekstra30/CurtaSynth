using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>
/// Zero-delay-feedback state-variable filter (Simper/Cytomic topology): stable under fast
/// modulation, which matters once the mod matrix is sweeping cutoff.
/// </summary>
internal struct Svf
{
    private float _ic1, _ic2;

    public void Reset() => _ic1 = _ic2 = 0;

    public float Process(float input, in SvfCoefficients c, FilterType type)
    {
        float v3 = input - _ic2;
        float v1 = c.A1 * _ic1 + c.A2 * v3;
        float v2 = _ic2 + c.A2 * _ic1 + c.A3 * v3;
        _ic1 = 2 * v1 - _ic1;
        _ic2 = 2 * v2 - _ic2;
        return type switch
        {
            FilterType.BandPass => v1,
            FilterType.HighPass => input - c.K * v1 - v2,
            _ => v2, // low-pass (12 and 24)
        };
    }
}

internal readonly struct SvfCoefficients
{
    public readonly float K, A1, A2, A3;

    /// <param name="resonance">0..1; near 1 the filter rings strongly.</param>
    public SvfCoefficients(float cutoffHz, float resonance, int sampleRate)
    {
        float fc = Math.Clamp(cutoffHz, 10f, sampleRate * 0.45f);
        float g = MathF.Tan(MathF.PI * fc / sampleRate);
        K = 1.414f - 1.39f * Math.Clamp(resonance, 0f, 1f); // Q from 0.707 (flat) to ~60
        A1 = 1f / (1f + g * (g + K));
        A2 = g * A1;
        A3 = g * A2;
    }
}

/// <summary>A voice's filter: two channels (for stereo grains), each two stages (for 24 dB/oct).</summary>
internal struct VoiceFilter
{
    private Svf _l1, _l2, _r1, _r2;

    public void Reset() { _l1.Reset(); _l2.Reset(); _r1.Reset(); _r2.Reset(); }

    public float ProcessLeft(float x, in SvfCoefficients c, FilterType type)
    {
        float y = _l1.Process(x, c, type);
        return type == FilterType.LowPass24 ? _l2.Process(y, c, type) : y;
    }

    public float ProcessRight(float x, in SvfCoefficients c, FilterType type)
    {
        float y = _r1.Process(x, c, type);
        return type == FilterType.LowPass24 ? _r2.Process(y, c, type) : y;
    }
}
