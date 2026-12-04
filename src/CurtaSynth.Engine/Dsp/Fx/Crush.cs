namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Lo-fi: sample-rate reduction (sample and hold at RATE Hz, no anti-aliasing, on purpose),
/// bit reduction to BITS (fractional bits blend smoothly) and a bed of hiss. MIX crossfades.
/// </summary>
internal sealed class Crush(int sampleRate)
{
    private Rng _rng = new(0xC0FFEE);
    private float _heldL, _heldR, _hold = 1f;

    public float Bits = 8f, Rate = 12000f, Noise, Mix;

    public void Process(Span<float> left, Span<float> right)
    {
        float levels = MathF.Pow(2f, Math.Clamp(Bits, 1f, 16f) - 1f);
        float step = Math.Clamp(Rate, 100f, sampleRate) / sampleRate;
        float hiss = 0.05f * Math.Clamp(Noise, 0f, 1f) * Math.Clamp(Noise, 0f, 1f);
        float wet = Math.Clamp(Mix, 0f, 1f), dry = 1f - wet;

        for (int i = 0; i < left.Length; i++)
        {
            _hold += step;
            if (_hold >= 1f)
            {
                _hold -= 1f;
                _heldL = MathF.Round(left[i] * levels) / levels;
                _heldR = MathF.Round(right[i] * levels) / levels;
            }
            float n = hiss * _rng.NextBipolar();
            left[i] = left[i] * dry + (_heldL + n) * wet;
            right[i] = right[i] * dry + (_heldR + n) * wet;
        }
    }
}
