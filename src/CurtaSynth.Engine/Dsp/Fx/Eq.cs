namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Three-band EQ: low shelf at 150 Hz, a peak at MID FREQ, high shelf at 5 kHz, each ±15 dB
/// (RBJ biquads). MIX is AMOUNT: it scales all three gains, so 0 is flat. Coefficients are
/// recomputed only when a setting changes.
/// </summary>
internal sealed class Eq(int sampleRate)
{
    private const float LowHz = 150f, HighHz = 5000f, MidQ = 0.9f;

    private Biquad _low, _mid, _high;
    private float _setLow = float.NaN, _setMid, _setFreq, _setHigh;

    /// <summary>Gains in dB.</summary>
    public float Low, Mid, MidFreq = 1000f, High, Mix;

    public void Process(Span<float> left, Span<float> right)
    {
        float amount = Math.Clamp(Mix, 0f, 1f);
        float low = amount * Low, mid = amount * Mid, high = amount * High, freq = Math.Clamp(MidFreq, 40f, 16000f);
        if (low != _setLow || mid != _setMid || freq != _setFreq || high != _setHigh)
        {
            (_setLow, _setMid, _setFreq, _setHigh) = (low, mid, freq, high);
            _low.SetShelf(sampleRate, LowHz, low, high: false);
            _mid.SetPeak(sampleRate, freq, mid, MidQ);
            _high.SetShelf(sampleRate, HighHz, high, high: true);
        }
        for (int i = 0; i < left.Length; i++)
        {
            float l = left[i], r = right[i];
            _low.Process(ref l, ref r);
            _mid.Process(ref l, ref r);
            _high.Process(ref l, ref r);
            left[i] = l;
            right[i] = r;
        }
    }

    /// <summary>Stereo biquad (transposed direct form II), RBJ cookbook coefficients.</summary>
    private struct Biquad
    {
        private float _b0, _b1, _b2, _a1, _a2;
        private float _l1, _l2, _r1, _r2;

        public void SetPeak(int rate, float hz, float db, float q)
        {
            float a = MathF.Pow(10f, db / 40f), w = 2f * MathF.PI * hz / rate;
            float alpha = MathF.Sin(w) / (2f * q), cos = MathF.Cos(w);
            Set(1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a);
        }

        public void SetShelf(int rate, float hz, float db, bool high)
        {
            float a = MathF.Pow(10f, db / 40f), w = 2f * MathF.PI * hz / rate;
            float cos = MathF.Cos(w), alpha = MathF.Sin(w) / 2f * MathF.Sqrt(2f); // slope 1
            float sq = 2f * MathF.Sqrt(a) * alpha, s = high ? -1f : 1f;
            Set(a * (a + 1 - s * (a - 1) * cos + sq), s * 2 * a * (a - 1 - s * (a + 1) * cos), a * (a + 1 - s * (a - 1) * cos - sq),
                a + 1 + s * (a - 1) * cos + sq, -s * 2 * (a - 1 + s * (a + 1) * cos), a + 1 + s * (a - 1) * cos - sq);
        }

        private void Set(float b0, float b1, float b2, float a0, float a1, float a2)
        {
            _b0 = b0 / a0; _b1 = b1 / a0; _b2 = b2 / a0; _a1 = a1 / a0; _a2 = a2 / a0;
        }

        public void Process(ref float l, ref float r)
        {
            float yl = _b0 * l + _l1;
            _l1 = _b1 * l - _a1 * yl + _l2;
            _l2 = _b2 * l - _a2 * yl;
            float yr = _b0 * r + _r1;
            _r1 = _b1 * r - _a1 * yr + _r2;
            _r2 = _b2 * r - _a2 * yr;
            l = yl;
            r = yr;
        }
    }
}
