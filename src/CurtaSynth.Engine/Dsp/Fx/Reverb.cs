namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Stereo algorithmic reverb:
///   pre-delay → 4 series all-pass diffusers → 8-line feedback delay network.
/// - Lines are mixed by a Householder matrix, damped by a one-pole low-pass, and given
///   per-line gains for the requested RT60.
/// - Two lines are slowly modulated, which avoids metallic ringing in long ambient tails.
/// - Left output takes the even lines, right the odd, so the tail is naturally wide.
/// </summary>
internal sealed class Reverb
{
    private const int Lines = 8;
    private static readonly int[] BaseLengths = [1031, 1327, 1523, 1801, 2053, 2311, 2633, 2971]; // mutually prime-ish, at 48 kHz
    private static readonly int[] DiffuserLengths = [142, 107, 379, 277];
    private const float MaxSizeScale = 1.6f;
    private const float ModDepth = 6f; // samples

    private readonly int _rate;
    private readonly DelayLine _predelay;
    private readonly DelayLine[] _lines = new DelayLine[Lines];
    private readonly DelayLine[] _diffusers = new DelayLine[4];
    private readonly float[] _damp = new float[Lines];
    private readonly float[] _out = new float[Lines];
    private readonly float[] _lengths = new float[Lines];
    private readonly float[] _gains = new float[Lines];
    private double _modPhase;

    public float Decay = 3f, Size = 0.7f, Damp = 0.4f, Predelay = 0.02f, Mix;

    /// <summary>Output only the reverb (for a send bus), instead of adding it to the input.</summary>
    public bool WetOnly;

    public Reverb(int sampleRate)
    {
        _rate = sampleRate;
        float scale = sampleRate / 48000f;
        _predelay = new DelayLine((int)(0.25f * sampleRate) + 4);
        for (int i = 0; i < Lines; i++) _lines[i] = new DelayLine((int)(BaseLengths[i] * scale * MaxSizeScale + ModDepth + 8));
        for (int i = 0; i < 4; i++) _diffusers[i] = new DelayLine((int)(DiffuserLengths[i] * scale) + 4);
    }

    public void Process(Span<float> left, Span<float> right)
    {
        // Per-block coefficients.
        float scale = _rate / 48000f * (0.4f + 1.2f * Math.Clamp(Size, 0f, 1f));
        float rt60 = Math.Clamp(Decay, 0.1f, 60f);
        for (int l = 0; l < Lines; l++)
        {
            _lengths[l] = BaseLengths[l] * scale;
            _gains[l] = MathF.Pow(10f, -3f * _lengths[l] / (rt60 * _rate)); // −60 dB after rt60 seconds
        }
        float dampCoeff = 1f - MathF.Exp(-2f * MathF.PI * (18000f * MathF.Pow(1f - Math.Clamp(Damp, 0f, 1f), 2) + 800f) / _rate);
        float pre = Math.Clamp(Predelay, 0f, 0.25f) * _rate;
        double modInc = 0.37 / _rate;

        for (int i = 0; i < left.Length; i++)
        {
            _predelay.Write(0.5f * (left[i] + right[i]));
            float x = pre >= 1f ? _predelay.Read(pre) : 0.5f * (left[i] + right[i]);

            // Diffusion: Schroeder all-passes smear the input into a dense wash.
            for (int d = 0; d < 4; d++)
            {
                DelayLine ap = _diffusers[d];
                float delayed = ap.Read((int)(DiffuserLengths[d] * _rate / 48000f));
                float v = x + 0.6f * delayed;
                ap.Write(v);
                x = delayed - 0.6f * v;
            }

            _modPhase += modInc;
            if (_modPhase >= 1) _modPhase -= 1;
            float m0 = SineTable.Sin(_modPhase) * ModDepth, m1 = SineTable.Sin(_modPhase + 0.3) * ModDepth;

            float sum = 0;
            for (int l = 0; l < Lines; l++)
            {
                float len = _lengths[l] + (l == 1 ? m0 : l == 6 ? m1 : 0f);
                float y = _lines[l].Read(len);
                _damp[l] += (y - _damp[l]) * dampCoeff;
                _out[l] = _damp[l] * _gains[l];
                sum += _out[l];
            }

            // Householder feedback: y − (2/N)·Σy keeps energy while mixing every line into every other.
            float h = sum * (2f / Lines);
            float wetL = 0, wetR = 0;
            for (int l = 0; l < Lines; l++)
            {
                _lines[l].Write(x + _out[l] - h);
                if ((l & 1) == 0) wetL += _out[l]; else wetR += _out[l];
            }

            left[i] = (WetOnly ? 0f : left[i]) + wetL * 0.35f * Mix;
            right[i] = (WetOnly ? 0f : right[i]) + wetR * 0.35f * Mix;
        }
    }
}
