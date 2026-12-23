using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Flanger: a very short modulated delay with feedback, mixed with the dry signal into a sweeping
/// comb. DELAY sets the longest delay (0.3–10 ms) and DEPTH how far the sweep comes down from it.
/// Negative FEEDBACK gives the hollow sound. WIDTH is the right channel's LFO offset (up to half a
/// cycle), TONE darkens the feedback, and LOW CUT leaves the bass out of the comb.
/// </summary>
internal sealed class Flanger(int sampleRate)
{
    public const float MaxDelayMs = 10f;

    private readonly DelayLine _left = new((int)(0.012f * sampleRate));
    private readonly DelayLine _right = new((int)(0.012f * sampleRate));
    private double _phase;
    private float _lastL, _lastR;
    private OnePole _toneL, _toneR, _cutL, _cutR;

    public float Rate = 0.2f, Depth = 0.7f, Feedback = 0.5f, Delay = 4f, Mix;
    /// <summary>0..1, Hz (20 kHz = off) and Hz (0 = off).</summary>
    public float Width = EngineDefaults.FlangerWidth, Tone = EngineDefaults.FlangerTone, LowCut;

    public void Process(Span<float> left, Span<float> right)
    {
        double inc = Math.Clamp(Rate, 0.01f, 20f) / sampleRate;
        float longest = Math.Clamp(Delay, 0.3f, MaxDelayMs) * sampleRate / 1000f;
        float depth = 0.95f * Math.Clamp(Depth, 0f, 1f);
        float fb = Math.Clamp(Feedback, -0.95f, 0.95f);
        float wet = 0.5f * Math.Clamp(Mix, 0f, 1f), dry = 1f - wet;
        double offset = 0.5 * Math.Clamp(Width, 0f, 1f);
        bool tone = Tone < OnePole.OpenHz, lowCut = LowCut > 0;
        float toneCoeff = OnePole.Coefficient(Tone, sampleRate), cutCoeff = OnePole.Coefficient(LowCut, sampleRate);

        for (int i = 0; i < left.Length; i++)
        {
            _phase += inc;
            if (_phase >= 1) _phase -= 1;
            float ml = 0.5f + 0.5f * SineTable.Sin(_phase);
            float mr = 0.5f + 0.5f * SineTable.Sin(_phase + offset);

            float xl = left[i], xr = right[i];
            if (lowCut)
            {
                xl = _cutL.HighPass(xl, cutCoeff);
                xr = _cutR.HighPass(xr, cutCoeff);
            }
            _left.Write(xl + fb * _lastL);
            _right.Write(xr + fb * _lastR);
            _lastL = _left.Read(longest * (1f - depth * ml));
            _lastR = _right.Read(longest * (1f - depth * mr));
            if (tone)
            {
                _lastL = _toneL.LowPass(_lastL, toneCoeff);
                _lastR = _toneR.LowPass(_lastR, toneCoeff);
            }
            left[i] = left[i] * dry + _lastL * wet;
            right[i] = right[i] * dry + _lastR * wet;
        }
    }
}
