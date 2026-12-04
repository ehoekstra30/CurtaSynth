using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Saturation: gain → waveshaper → tone (one-pole low-pass) → DC blocker, crossfaded with the
/// dry signal by MIX. The output is level-compensated so turning DRIVE up adds grit, not volume.
/// SOFT = tanh, HARD = clip, TUBE = asymmetric (even harmonics), FOLD = sine wavefolder.
/// Not oversampled: high DRIVE aliases, and TONE is there to tame it.
/// </summary>
internal sealed class Drive(int sampleRate)
{
    private float _toneL, _toneR, _dcInL, _dcInR, _dcOutL, _dcOutR;

    /// <summary>Gain in dB (0..36).</summary>
    public float Gain = 12f, Tone = 8000f, Mix;
    public DriveShape Shape = DriveShape.Soft;

    public void Process(Span<float> left, Span<float> right)
    {
        float g = MathF.Pow(10f, Math.Clamp(Gain, 0f, 48f) / 20f);
        float comp = 0.25f / MathF.Tanh(0.25f * g); // a 0.25 input comes out at about 0.25
        float toneCoeff = 1f - MathF.Exp(-2f * MathF.PI * Math.Clamp(Tone, 200f, 20000f) / sampleRate);
        float dc = 1f - 2f * MathF.PI * 10f / sampleRate; // 10 Hz high-pass
        float wet = Math.Clamp(Mix, 0f, 1f), dry = 1f - wet;

        for (int i = 0; i < left.Length; i++)
        {
            float sl = Shaped(left[i] * g) * comp, sr = Shaped(right[i] * g) * comp;
            _toneL += (sl - _toneL) * toneCoeff;
            _toneR += (sr - _toneR) * toneCoeff;
            float ol = _toneL - _dcInL + dc * _dcOutL;
            float or = _toneR - _dcInR + dc * _dcOutR;
            _dcInL = _toneL; _dcOutL = ol;
            _dcInR = _toneR; _dcOutR = or;
            left[i] = left[i] * dry + ol * wet;
            right[i] = right[i] * dry + or * wet;
        }
    }

    private float Shaped(float x) => Shape switch
    {
        DriveShape.Hard => Math.Clamp(x, -1f, 1f),
        DriveShape.Tube => x >= 0 ? MathF.Tanh(x) : MathF.Tanh(1.8f * x) / 1.8f,
        DriveShape.Fold => MathF.Sin(x),
        _ => MathF.Tanh(x),
    };
}
