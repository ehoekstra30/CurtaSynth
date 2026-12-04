namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>Stereo chorus: one modulated delay per channel, LFOs in quadrature for width.</summary>
internal sealed class Chorus(int sampleRate)
{
    private const float BaseDelayMs = 12f, MaxSweepMs = 7f;

    private readonly DelayLine _left = new((int)(0.03f * sampleRate));
    private readonly DelayLine _right = new((int)(0.03f * sampleRate));
    private double _phase;

    public float Rate = 0.6f, Depth = 0.5f, Mix;

    public void Process(Span<float> left, Span<float> right)
    {
        float msToSamples = sampleRate / 1000f;
        float baseDelay = BaseDelayMs * msToSamples, sweep = MaxSweepMs * Depth * msToSamples;
        double inc = Rate / sampleRate;
        float wet = Mix, dry = 1f - 0.5f * Mix; // classic chorus: dry stays mostly present

        for (int i = 0; i < left.Length; i++)
        {
            _phase += inc;
            if (_phase >= 1) _phase -= 1;
            float ml = 0.5f + 0.5f * SineTable.Sin(_phase);
            float mr = 0.5f + 0.5f * SineTable.Sin(_phase + 0.25);

            _left.Write(left[i]);
            _right.Write(right[i]);
            float wl = _left.Read(baseDelay + sweep * ml);
            float wr = _right.Read(baseDelay + sweep * mr);
            left[i] = left[i] * dry + wl * wet;
            right[i] = right[i] * dry + wr * wet;
        }
    }
}
