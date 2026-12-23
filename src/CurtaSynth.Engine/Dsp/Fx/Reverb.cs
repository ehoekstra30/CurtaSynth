using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Stereo algorithmic reverb:
///   low / high cut → pre-delay (tapped for early reflections) → 4 series all-pass diffusers
///   → 8-line feedback delay network → width → ducking.
/// - Lines are mixed by a Householder matrix, damped by a one-pole low-pass, and given
///   per-line gains for the requested RT60. BASS scales the RT60 below about 250 Hz.
/// - Two lines are slowly modulated, which avoids metallic ringing in long ambient tails. More MOD
///   than the default sets the other six moving too.
/// - SHIMMER feeds the tail back in an octave up. Its gain follows the decay, so the loop always dies away.
/// - FREEZE closes the input and makes the network lossless: the tail holds until it is released.
/// - Left output takes the even lines, right the odd, so the tail is naturally wide.
/// With every setting at its default, the extra stages are skipped.
/// </summary>
internal sealed class Reverb
{
    private const int Lines = 8;
    private static readonly int[] BaseLengths = [1031, 1327, 1523, 1801, 2053, 2311, 2633, 2971]; // mutually prime-ish, at 48 kHz
    private static readonly int[] DiffuserLengths = [142, 107, 379, 277];
    private static readonly float[] EarlyLeftMs = [7.1f, 13.7f, 21.9f, 31.3f, 43.1f, 58.7f];
    private static readonly float[] EarlyRightMs = [9.3f, 16.1f, 25.7f, 35.9f, 48.7f, 67.3f];
    private static readonly float[] EarlyGains = [1f, -0.84f, 0.71f, 0.59f, -0.5f, 0.42f];
    private const float MaxSizeScale = 1.6f;
    private const float MaxModDepth = 24f, StillModDepth = 6f; // samples; above the second, every line moves
    private const float MaxPredelay = 0.25f, BassHz = 250f;

    private readonly int _rate;
    private readonly DelayLine _predelay, _octave;
    private readonly DelayLine[] _lines = new DelayLine[Lines];
    private readonly DelayLine[] _diffusers = new DelayLine[4];
    private readonly float[] _damp = new float[Lines];
    private readonly float[] _bass = new float[Lines];
    private readonly float[] _out = new float[Lines];
    private readonly float[] _lengths = new float[Lines];
    private readonly float[] _gains = new float[Lines];
    private readonly float[] _bassGains = new float[Lines];
    private double _modPhase;
    private float _modDepth = -1f; // smoothed, samples
    private float _open = 1f;      // 1 = running, 0 = frozen (smoothed)
    private float _octavePhase, _shimmerIn;
    private OnePole _lowCut, _highCut, _shimmerTone1, _shimmerTone2, _shimmerCut;
    private Ducker _ducker;

    public float Decay = 3f, Size = 0.7f, Damp = 0.4f, Predelay = 0.02f, Mix;

    /// <summary>0..1: how much the input is smeared before the tail. Low = separate echoes, high = smooth wash.</summary>
    public float Diffusion = EngineDefaults.ReverbDiffusion;
    /// <summary>0 = mono tail, 1 = natural, up to 1.5.</summary>
    public float Width = EngineDefaults.ReverbWidth;
    /// <summary>Hz into the reverb. LowCut 0 and HighCut at 20 kHz are off.</summary>
    public float LowCut, HighCut = EngineDefaults.ReverbHighCut;
    /// <summary>Decay time of the bass as a multiple of <see cref="Decay"/>.</summary>
    public float Bass = EngineDefaults.ReverbBass;
    /// <summary>0..1 levels of the early reflections, the octave-up tail and the ducking.</summary>
    public float Early, Shimmer, Duck;
    /// <summary>0..1 modulation depth, and its rate in Hz.</summary>
    public float Mod = EngineDefaults.ReverbMod, ModRate = EngineDefaults.ReverbModRate;
    public bool Freeze;

    /// <summary>Output only the reverb (for a send bus), instead of adding it to the input.</summary>
    public bool WetOnly;

    public Reverb(int sampleRate)
    {
        _rate = sampleRate;
        float scale = sampleRate / 48000f;
        _predelay = new DelayLine((int)((MaxPredelay + 0.068f * MaxSizeScale) * sampleRate) + 4);
        _octave = new DelayLine((int)(0.06f * sampleRate));
        for (int i = 0; i < Lines; i++) _lines[i] = new DelayLine((int)(BaseLengths[i] * scale * MaxSizeScale + MaxModDepth + 8));
        for (int i = 0; i < 4; i++) _diffusers[i] = new DelayLine((int)(DiffuserLengths[i] * scale) + 4);
    }

    public void Process(Span<float> left, Span<float> right)
    {
        // Per-block coefficients.
        float sizeScale = 0.4f + 1.2f * Math.Clamp(Size, 0f, 1f);
        float scale = _rate / 48000f * sizeScale;
        float rt60 = Math.Clamp(Decay, 0.1f, 60f), bass = Math.Clamp(Bass, 0.1f, 4f);
        bool splitBass = MathF.Abs(bass - 1f) > 0.005f;
        for (int l = 0; l < Lines; l++)
        {
            _lengths[l] = Freeze ? MathF.Round(BaseLengths[l] * scale) : BaseLengths[l] * scale; // whole samples: no interpolation loss
            _gains[l] = MathF.Pow(10f, -3f * _lengths[l] / (rt60 * _rate)); // −60 dB after rt60 seconds
            _bassGains[l] = splitBass ? MathF.Pow(10f, -3f * _lengths[l] / (rt60 * bass * _rate)) : _gains[l];
        }
        float dampCoeff = 1f - MathF.Exp(-2f * MathF.PI * (18000f * MathF.Pow(1f - Math.Clamp(Damp, 0f, 1f), 2) + 800f) / _rate);
        float bassCoeff = OnePole.Coefficient(BassHz, _rate);
        float pre = Math.Clamp(Predelay, 0f, MaxPredelay) * _rate;
        float diffusion = 0.75f * Math.Clamp(Diffusion, 0f, 1f);
        double modInc = Math.Clamp(ModRate, 0.01f, 10f) / _rate;

        float modTarget = Freeze ? 0f : MaxModDepth * Math.Clamp(Mod, 0f, 1f);
        if (_modDepth < 0) _modDepth = modTarget;
        float openTarget = Freeze ? 0f : 1f, glide = 1f - MathF.Exp(-1f / (0.015f * _rate));

        bool lowCut = LowCut > 0, highCut = HighCut < OnePole.OpenHz;
        float lowCutCoeff = OnePole.Coefficient(LowCut, _rate), highCutCoeff = OnePole.Coefficient(HighCut, _rate);
        float early = 1.2f * Math.Clamp(Early, 0f, 1f), earlyScale = sizeScale * _rate / 1000f;
        float width = Math.Clamp(Width, 0f, 1.5f), duck = Math.Clamp(Duck, 0f, 1f);
        var (attack, release) = Ducker.Coefficients(_rate);

        // SHIMMER: the lines' sum is about sqrt(8 g² / (1 − g²)) times the input, so this gain keeps the
        // loop through the octave shifter below 1 at any decay (and at 0 when frozen).
        float shimmer = Math.Clamp(Shimmer, 0f, 1f), g = splitBass && bass > 1f ? _bassGains[4] : _gains[4];
        float shimmerGain = Freeze ? 0f : 0.9f * shimmer * MathF.Sqrt((1f - g * g) / (Lines * g * g));
        float shimmerCoeff = OnePole.Coefficient(5000f, _rate), shimmerCut = OnePole.Coefficient(200f, _rate);
        float window = 0.05f * _rate;

        for (int i = 0; i < left.Length; i++)
        {
            float mono = 0.5f * (left[i] + right[i]), input = mono;
            if (_open != openTarget)
            {
                _open += (openTarget - _open) * glide;
                if (MathF.Abs(_open - openTarget) < 1e-4f) _open = openTarget;
            }
            if (lowCut) input = _lowCut.HighPass(input, lowCutCoeff);
            if (highCut) input = _highCut.LowPass(input, highCutCoeff);
            input *= _open;

            _predelay.Write(input);
            float x = pre >= 1f ? _predelay.Read(pre) : input;

            float wetL = 0, wetR = 0;
            if (early > 0)
            {
                for (int t = 0; t < EarlyGains.Length; t++)
                {
                    wetL += EarlyGains[t] * _predelay.Read(pre + EarlyLeftMs[t] * earlyScale);
                    wetR += EarlyGains[t] * _predelay.Read(pre + EarlyRightMs[t] * earlyScale);
                }
                wetL *= early;
                wetR *= early;
            }

            if (shimmerGain > 0) x += OctaveUp(_shimmerCut.HighPass(_shimmerIn, shimmerCut), shimmerCoeff, window, shimmerGain);

            // Diffusion: Schroeder all-passes smear the input into a dense wash.
            for (int d = 0; d < 4; d++)
            {
                DelayLine ap = _diffusers[d];
                float delayed = ap.Read((int)(DiffuserLengths[d] * _rate / 48000f));
                float v = x + diffusion * delayed;
                ap.Write(v);
                x = delayed - diffusion * v;
            }

            _modPhase += modInc;
            if (_modPhase >= 1) _modPhase -= 1;
            _modDepth += (modTarget - _modDepth) * glide;
            float m0 = SineTable.Sin(_modPhase) * _modDepth, m1 = SineTable.Sin(_modPhase + 0.3) * _modDepth;
            float others = _modDepth - StillModDepth; // how far the other six lines move
            bool allMove = others > 0.01f;

            float sum = 0;
            for (int l = 0; l < Lines; l++)
            {
                float len = _lengths[l];
                if (l == 1) len += m0;
                else if (l == 6) len += m1;
                else if (allMove) len += SineTable.Sin(_modPhase + l * 0.125) * others;
                float y = _lines[l].Read(len);
                _damp[l] += (y - _damp[l]) * dampCoeff;
                float o = _damp[l] * _gains[l];
                if (splitBass)
                {
                    _bass[l] += (_damp[l] - _bass[l]) * bassCoeff;
                    o += (_bassGains[l] - _gains[l]) * _bass[l];
                }
                if (_open < 1f) o = y + (o - y) * _open; // frozen: straight round, nothing lost
                _out[l] = o;
                sum += o;
            }
            _shimmerIn = sum;

            // Householder feedback: y − (2/N)·Σy keeps energy while mixing every line into every other.
            float h = sum * (2f / Lines);
            for (int l = 0; l < Lines; l++)
            {
                _lines[l].Write(x + _out[l] - h);
                if ((l & 1) == 0) wetL += _out[l]; else wetR += _out[l];
            }

            if (width != 1f)
            {
                float mid = 0.5f * (wetL + wetR), side = 0.5f * (wetL - wetR) * width;
                wetL = mid + side;
                wetR = mid - side;
            }
            float level = 0.35f * Mix;
            if (duck > 0) level *= _ducker.Next(mono, duck, attack, release);
            left[i] = (WetOnly ? 0f : left[i]) + wetL * level;
            right[i] = (WetOnly ? 0f : right[i]) + wetR * level;
        }
    }

    /// <summary>
    /// Two read heads half a window apart, each sweeping towards the write head (so playing at double
    /// speed) and faded out where it jumps back. The low-pass before it keeps the octave from aliasing; the caller's
    /// high-pass matters too, because an octave above almost-DC is still almost-DC and would build up.
    /// </summary>
    private float OctaveUp(float x, float toneCoeff, float window, float gain)
    {
        _octave.Write(_shimmerTone2.LowPass(_shimmerTone1.LowPass(x, toneCoeff), toneCoeff));
        _octavePhase += 1f / window;
        if (_octavePhase >= 1f) _octavePhase -= 1f;
        float other = _octavePhase >= 0.5f ? _octavePhase - 0.5f : _octavePhase + 0.5f;
        float fade = 0.5f - 0.5f * SineTable.CosPi(2.0 * _octavePhase);
        float y = _octave.Read(1f + window * (1f - _octavePhase)) * fade + _octave.Read(1f + window * (1f - other)) * (1f - fade);
        return MathF.Tanh(y * gain); // linear at normal levels, a hard bound if a tone ever lines up with the loop
    }
}
