using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Stereo / ping-pong delay. Every pass through the feedback path is filtered (TONE low-pass,
/// LOW CUT) and optionally saturated (DRIVE), so repeats change as they fade. OFFSET stretches or
/// shortens the right side's time, MOD wobbles both like worn tape, DIFFUSE smears repeats into a cloud.
/// Delay time glides when changed, like tape, rather than clicking.
/// </summary>
internal sealed class StereoDelay
{
    public const float MaxSeconds = 2f;
    private const float MaxModSeconds = 0.005f;
    private const int Smears = 3;
    private static readonly float[] SmearLeftMs = [4.7f, 11.3f, 23.9f], SmearRightMs = [5.3f, 12.7f, 21.1f];

    private readonly int _rate;
    private readonly DelayLine _left, _right;
    private readonly DelayLine[] _smearL = new DelayLine[Smears], _smearR = new DelayLine[Smears];
    private float _timeL = -1, _timeR; // smoothed delays in samples
    private float _toneL, _toneR, _modDepth;
    private double _modPhase;
    private OnePole _cutL, _cutR;
    private Ducker _ducker;

    public float Time = 0.375f, Feedback = 0.4f, Tone = 6000f, Mix;
    public DelayMode Mode = DelayMode.PingPong;

    /// <summary>Hz, high-pass in the feedback path (0 = off).</summary>
    public float LowCut;
    /// <summary>0 = mono echoes, 1 = full stereo.</summary>
    public float Width = EngineDefaults.DelayWidth;
    /// <summary>−0.5..+0.5: the right side's time relative to the left's.</summary>
    public float Offset;
    /// <summary>0..1: smearing, feedback saturation, ducking, and time modulation (rate in Hz).</summary>
    public float Diffusion, Drive, Duck, Mod, ModRate = EngineDefaults.DelayModRate;

    /// <summary>Output only the echoes (for a send bus), instead of adding them to the input.</summary>
    public bool WetOnly;

    public StereoDelay(int sampleRate)
    {
        _rate = sampleRate;
        _left = new DelayLine((int)((MaxSeconds + MaxModSeconds) * sampleRate) + 16);
        _right = new DelayLine((int)((MaxSeconds + MaxModSeconds) * sampleRate) + 16);
        for (int s = 0; s < Smears; s++)
        {
            _smearL[s] = new DelayLine((int)(SmearLeftMs[s] * sampleRate / 1000f) + 4);
            _smearR[s] = new DelayLine((int)(SmearRightMs[s] * sampleRate / 1000f) + 4);
        }
    }

    public void Process(Span<float> left, Span<float> right)
    {
        float time = Math.Clamp(Time, 0.001f, MaxSeconds);
        float targetL = time * _rate;
        float targetR = Math.Clamp(time * (1f + Math.Clamp(Offset, -0.5f, 0.5f)), 0.001f, MaxSeconds) * _rate;
        if (_timeL < 0) (_timeL, _timeR) = (targetL, targetR);
        float glide = 1f - MathF.Exp(-1f / (0.08f * _rate));
        float toneCoeff = 1f - MathF.Exp(-2f * MathF.PI * Math.Clamp(Tone, 100f, 20000f) / _rate);
        float fb = Math.Clamp(Feedback, 0f, 0.95f);

        bool lowCut = LowCut > 0;
        float cutCoeff = OnePole.Coefficient(LowCut, _rate);
        float drive = Math.Clamp(Drive, 0f, 1f), gain = 1f + 7f * drive * drive;
        float smear = Math.Clamp(Diffusion, 0f, 1f), width = Math.Clamp(Width, 0f, 1f), duck = Math.Clamp(Duck, 0f, 1f);
        float modRate = Math.Clamp(ModRate, 0.01f, 20f);
        // Less travel at faster rates, so MOD is a similar amount of pitch wobble across the range.
        float modTarget = MaxModSeconds * _rate * Math.Clamp(Mod, 0f, 1f) / MathF.Max(1f, modRate);
        double modInc = modRate / _rate;
        var (attack, release) = Ducker.Coefficients(_rate);

        for (int i = 0; i < left.Length; i++)
        {
            _timeL += (targetL - _timeL) * glide;
            _timeR += (targetR - _timeR) * glide;
            float readL = _timeL, readR = _timeR;
            _modDepth += (modTarget - _modDepth) * glide;
            if (_modDepth > 1e-3f)
            {
                _modPhase += modInc;
                if (_modPhase >= 1) _modPhase -= 1;
                readL += _modDepth * (0.5f + 0.5f * SineTable.Sin(_modPhase));
                readR += _modDepth * (0.5f + 0.5f * SineTable.Sin(_modPhase + 0.25));
            }
            float dl = _left.Read(readL), dr = _right.Read(readR);
            _toneL += (dl - _toneL) * toneCoeff;
            _toneR += (dr - _toneR) * toneCoeff;

            float backL = _toneL, backR = _toneR;
            if (lowCut)
            {
                backL = _cutL.HighPass(backL, cutCoeff);
                backR = _cutR.HighPass(backR, cutCoeff);
            }
            if (drive > 0) // unity gain when quiet, never more: the loop stays stable
            {
                backL = MathF.Tanh(backL * gain) / gain;
                backR = MathF.Tanh(backR * gain) / gain;
            }

            float inL, inR;
            if (Mode == DelayMode.PingPong)
            {
                // Mono input enters the left line; repeats bounce L → R → L.
                inL = 0.5f * (left[i] + right[i]) + backR * fb;
                inR = backL * fb;
            }
            else
            {
                inL = left[i] + backL * fb;
                inR = right[i] + backR * fb;
            }
            if (smear > 0)
            {
                inL += (Smear(_smearL, SmearLeftMs, inL) - inL) * smear;
                inR += (Smear(_smearR, SmearRightMs, inR) - inR) * smear;
            }
            _left.Write(inL);
            _right.Write(inR);

            if (width != 1f)
            {
                float mid = 0.5f * (dl + dr), side = 0.5f * (dl - dr) * width;
                dl = mid + side;
                dr = mid - side;
            }
            float level = Mix;
            if (duck > 0) level *= _ducker.Next(0.5f * (left[i] + right[i]), duck, attack, release);
            left[i] = (WetOnly ? 0f : left[i]) + dl * level;
            right[i] = (WetOnly ? 0f : right[i]) + dr * level;
        }
    }

    /// <summary>Three all-passes in series: flat in level, so any blend with the input stays at or below unity.</summary>
    private float Smear(DelayLine[] stages, float[] ms, float x)
    {
        for (int s = 0; s < Smears; s++)
        {
            float delayed = stages[s].Read((int)(ms[s] * _rate / 1000f));
            float v = x + 0.6f * delayed;
            stages[s].Write(v);
            x = delayed - 0.6f * v;
        }
        return x;
    }
}
