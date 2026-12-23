using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Stereo chorus: 1–3 modulated delays per channel, spread evenly around the LFO cycle. WIDTH is the
/// right channel's LFO offset (up to half a cycle). FEEDBACK thickens it towards a flanger, and LOW CUT
/// keeps bass out of the moving part.
/// </summary>
internal sealed class Chorus(int sampleRate)
{
    public const int MaxVoices = 3;
    private const float MaxSweepMs = 7f, MaxDelayMs = 30f;

    private readonly DelayLine _left = new((int)(0.04f * sampleRate));
    private readonly DelayLine _right = new((int)(0.04f * sampleRate));
    private double _phase;
    private float _delay = -1f, _lastL, _lastR;
    private OnePole _cutL, _cutR;

    public float Rate = 0.6f, Depth = 0.5f, Mix;
    /// <summary>Shortest delay, ms.</summary>
    public float Delay = EngineDefaults.ChorusDelay;
    public int Voices = EngineDefaults.ChorusVoices;
    public float Feedback, Width = EngineDefaults.ChorusWidth;
    /// <summary>Hz (0 = off).</summary>
    public float LowCut;

    public void Process(Span<float> left, Span<float> right)
    {
        float msToSamples = sampleRate / 1000f;
        float target = Math.Clamp(Delay, 1f, MaxDelayMs) * msToSamples, sweep = MaxSweepMs * Depth * msToSamples;
        if (_delay < 0) _delay = target;
        float glide = 1f - MathF.Exp(-1f / (0.05f * sampleRate));
        double inc = Rate / sampleRate;
        float wet = Mix, dry = 1f - 0.5f * Mix; // classic chorus: dry stays mostly present
        int voices = Math.Clamp(Voices, 1, MaxVoices);
        float voiceGain = 1f / MathF.Sqrt(voices), fb = Math.Clamp(Feedback, 0f, 0.9f) / voices / voiceGain;
        double offset = 0.5 * Math.Clamp(Width, 0f, 1f);
        bool lowCut = LowCut > 0;
        float cutCoeff = OnePole.Coefficient(LowCut, sampleRate);

        for (int i = 0; i < left.Length; i++)
        {
            _phase += inc;
            if (_phase >= 1) _phase -= 1;
            _delay += (target - _delay) * glide;

            float xl = left[i], xr = right[i];
            if (lowCut)
            {
                xl = _cutL.HighPass(xl, cutCoeff);
                xr = _cutR.HighPass(xr, cutCoeff);
            }
            _left.Write(xl + fb * _lastL);
            _right.Write(xr + fb * _lastR);
            float wl = 0, wr = 0;
            for (int v = 0; v < voices; v++)
            {
                double phase = _phase + v / (double)voices;
                wl += _left.Read(_delay + sweep * (0.5f + 0.5f * SineTable.Sin(phase)));
                wr += _right.Read(_delay + sweep * (0.5f + 0.5f * SineTable.Sin(phase + offset)));
            }
            wl *= voiceGain;
            wr *= voiceGain;
            _lastL = wl;
            _lastR = wr;
            left[i] = left[i] * dry + wl * wet;
            right[i] = right[i] * dry + wr * wet;
        }
    }
}
