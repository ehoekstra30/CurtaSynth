using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>Shared FM patch settings.</summary>
internal struct FmSettings
{
    public int Algorithm;
    public float Feedback;
    public Float4 Ratio, Level, Decay, Sustain;
}

/// <summary>
/// One voice of 4-operator phase-modulation FM.
/// - Each operator has its own decay-to-sustain envelope, restarted at note on.
/// - Modulators' levels set modulation depth; carriers' levels set output volume.
/// </summary>
internal struct FmVoice
{
    /// <summary>Peak modulation index in radians at level 1 (level is squared for finer control low down).</summary>
    private const float MaxIndex = 4f * MathF.PI;
    private const float MaxFeedback = 2f; // radians
    private const double InvTwoPi = 1.0 / (2 * Math.PI);

    private Double4 _phase;
    private Float4 _envDecay; // 1 → 0 per operator
    private Float4 _out;
    private float _fb1, _fb2;

    public void Start(bool resetPhase)
    {
        for (int op = 0; op < 4; op++)
        {
            if (resetPhase) _phase[op] = 0;
            _envDecay[op] = 1f;
        }
        if (resetPhase) _fb1 = _fb2 = 0;
    }

    /// <param name="inc">Note frequency / sample rate.</param>
    public void Render(in FmSettings s, double inc, int sampleRate, Span<float> output)
    {
        int algo = s.Algorithm;
        Double4 opInc = default;
        Float4 index = default, coeff = default;
        Span<int> mods = stackalloc int[4];
        int carriers = 0;
        float carrierGain = 1f / MathF.Sqrt(FmAlgorithms.CarrierCount(algo));

        for (int op = 0; op < 4; op++)
        {
            opInc[op] = Math.Min(inc * s.Ratio[op], 0.49);
            index[op] = s.Level[op] * s.Level[op] * MaxIndex;
            coeff[op] = MathF.Exp(MathF.Log(0.001f) / MathF.Max(1f, s.Decay[op] * sampleRate)); // -60 dB over Decay
            mods[op] = FmAlgorithms.Modulators(algo, op);
            if (FmAlgorithms.IsCarrier(algo, op)) carriers |= 1 << op;
        }
        float feedback = s.Feedback * MaxFeedback;

        for (int i = 0; i < output.Length; i++)
        {
            for (int op = 3; op >= 0; op--)
            {
                double pm = 0;
                int mask = mods[op];
                if ((mask & 1) != 0) pm += _out[0] * index[0];
                if ((mask & 2) != 0) pm += _out[1] * index[1];
                if ((mask & 4) != 0) pm += _out[2] * index[2];
                if ((mask & 8) != 0) pm += _out[3] * index[3];
                if (op == 3) pm += feedback * (_fb1 + _fb2) * 0.5f; // averaged feedback tames the DX "screech"

                float sus = s.Sustain[op];
                float env = sus + (1f - sus) * _envDecay[op];
                _envDecay[op] *= coeff[op];

                _out[op] = SineTable.Sin(_phase[op] + pm * InvTwoPi) * env;
                double p = _phase[op] + opInc[op];
                _phase[op] = p >= 1 ? p - 1 : p;
            }
            _fb2 = _fb1;
            _fb1 = _out[3];

            float sum = 0;
            for (int op = 0; op < 4; op++)
                if ((carriers & (1 << op)) != 0) sum += _out[op] * s.Level[op];
            output[i] = sum * carrierGain;
        }
    }
}
