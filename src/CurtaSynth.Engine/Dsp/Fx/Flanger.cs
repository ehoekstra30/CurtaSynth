namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Flanger: a very short modulated delay with feedback, mixed with the dry signal into a sweeping
/// comb. DELAY sets the longest delay (0.3–10 ms) and DEPTH how far the sweep comes down from it.
/// Negative FEEDBACK gives the hollow sound. The right channel's LFO runs a quarter cycle ahead.
/// </summary>
internal sealed class Flanger(int sampleRate)
{
    public const float MaxDelayMs = 10f;

    private readonly DelayLine _left = new((int)(0.012f * sampleRate));
    private readonly DelayLine _right = new((int)(0.012f * sampleRate));
    private double _phase;
    private float _lastL, _lastR;

    public float Rate = 0.2f, Depth = 0.7f, Feedback = 0.5f, Delay = 4f, Mix;

    public void Process(Span<float> left, Span<float> right)
    {
        double inc = Math.Clamp(Rate, 0.01f, 20f) / sampleRate;
        float longest = Math.Clamp(Delay, 0.3f, MaxDelayMs) * sampleRate / 1000f;
        float depth = 0.95f * Math.Clamp(Depth, 0f, 1f);
        float fb = Math.Clamp(Feedback, -0.95f, 0.95f);
        float wet = 0.5f * Math.Clamp(Mix, 0f, 1f), dry = 1f - wet;

        for (int i = 0; i < left.Length; i++)
        {
            _phase += inc;
            if (_phase >= 1) _phase -= 1;
            float ml = 0.5f + 0.5f * SineTable.Sin(_phase);
            float mr = 0.5f + 0.5f * SineTable.Sin(_phase + 0.25);

            _left.Write(left[i] + fb * _lastL);
            _right.Write(right[i] + fb * _lastR);
            _lastL = _left.Read(longest * (1f - depth * ml));
            _lastR = _right.Read(longest * (1f - depth * mr));
            left[i] = left[i] * dry + _lastL * wet;
            right[i] = right[i] * dry + _lastR * wet;
        }
    }
}
