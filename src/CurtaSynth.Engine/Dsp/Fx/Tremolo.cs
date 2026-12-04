using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Tremolo: an LFO on the gain. MIX is the depth. WIDTH offsets the right channel's phase, up to
/// half a cycle, where it becomes an auto-pan. Gain changes are smoothed over ~2 ms so the
/// square shape doesn't click.
/// </summary>
internal sealed class Tremolo(int sampleRate)
{
    private double _phase;
    private float _gainL = 1f, _gainR = 1f;

    public float Rate = 4f, Width, Mix;
    public TremoloShape Shape = TremoloShape.Sine;

    public void Process(Span<float> left, Span<float> right)
    {
        double inc = Math.Clamp(Rate, 0.01f, 40f) / sampleRate;
        float depth = Math.Clamp(Mix, 0f, 1f), offset = 0.5f * Math.Clamp(Width, 0f, 1f);
        float smooth = 1f - MathF.Exp(-1f / (0.002f * sampleRate));

        for (int i = 0; i < left.Length; i++)
        {
            _phase += inc;
            if (_phase >= 1) _phase -= 1;
            float tl = 1f - depth * (1f - Wave(_phase));
            float tr = 1f - depth * (1f - Wave(_phase + offset));
            _gainL += (tl - _gainL) * smooth;
            _gainR += (tr - _gainR) * smooth;
            left[i] *= _gainL;
            right[i] *= _gainR;
        }
    }

    /// <summary>0 (silent) .. 1 (full level).</summary>
    private float Wave(double phase)
    {
        phase -= Math.Floor(phase);
        return Shape switch
        {
            TremoloShape.Triangle => (float)(phase < 0.5 ? 2 * phase : 2 - 2 * phase),
            TremoloShape.Square => phase < 0.5 ? 1f : 0f,
            _ => 0.5f + 0.5f * SineTable.Sin(phase),
        };
    }
}
