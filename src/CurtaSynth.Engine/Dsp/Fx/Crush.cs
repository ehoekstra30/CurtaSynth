using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Lo-fi: sample-rate reduction (sample and hold at RATE Hz, no anti-aliasing, on purpose),
/// bit reduction to BITS (fractional bits blend smoothly) and a bed of hiss. JITTER makes the hold
/// times uneven, like a failing clock; TONE is a low-pass on the result. MIX crossfades.
/// </summary>
internal sealed class Crush(int sampleRate)
{
    private Rng _rng = new(0xC0FFEE);
    private float _heldL, _heldR, _hold = 1f;
    private OnePole _toneL, _toneR;

    public float Bits = 8f, Rate = 12000f, Noise, Mix;
    /// <summary>0..1 unevenness of the hold times, and a low-pass in Hz (20 kHz = off).</summary>
    public float Jitter, Tone = EngineDefaults.CrushTone;

    public void Process(Span<float> left, Span<float> right)
    {
        float levels = MathF.Pow(2f, Math.Clamp(Bits, 1f, 16f) - 1f);
        float step = Math.Clamp(Rate, 100f, sampleRate) / sampleRate;
        float hiss = 0.05f * Math.Clamp(Noise, 0f, 1f) * Math.Clamp(Noise, 0f, 1f);
        float wet = Math.Clamp(Mix, 0f, 1f), dry = 1f - wet;
        float jitter = 0.9f * Math.Clamp(Jitter, 0f, 1f), toneCoeff = OnePole.Coefficient(Tone, sampleRate);
        bool tone = Tone < OnePole.OpenHz;

        for (int i = 0; i < left.Length; i++)
        {
            _hold += step;
            if (_hold >= 1f)
            {
                _hold -= 1f;
                if (jitter > 0) _hold += jitter * _rng.NextBipolar();
                _heldL = MathF.Round(left[i] * levels) / levels;
                _heldR = MathF.Round(right[i] * levels) / levels;
            }
            float n = hiss * _rng.NextBipolar();
            float ol = _heldL + n, or = _heldR + n;
            if (tone)
            {
                ol = _toneL.LowPass(ol, toneCoeff);
                or = _toneR.LowPass(or, toneCoeff);
            }
            left[i] = left[i] * dry + ol * wet;
            right[i] = right[i] * dry + or * wet;
        }
    }
}
