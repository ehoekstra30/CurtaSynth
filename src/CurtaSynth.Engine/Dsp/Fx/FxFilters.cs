namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>One-pole filter state shared by the effects' tone controls (6 dB per octave).</summary>
internal struct OnePole
{
    /// <summary>LOW CUT knobs read 0 as off; TONE and HIGH CUT knobs are off at the top of their range.</summary>
    public const float OpenHz = 19500f;

    private float _state;

    public static float Coefficient(float hz, int sampleRate) =>
        1f - MathF.Exp(-2f * MathF.PI * Math.Clamp(hz, 5f, 20000f) / sampleRate);

    public float LowPass(float x, float coefficient) => _state += (x - _state) * coefficient;

    public float HighPass(float x, float coefficient) => x - LowPass(x, coefficient);
}

/// <summary>
/// DUCK: turns an effect's wet signal down while the dry input plays, so echoes and tails bloom in
/// the gaps. A peak follower (5 ms attack, 250 ms release) drives a soft gain reduction.
/// </summary>
internal struct Ducker
{
    private float _envelope;

    public float Next(float input, float amount, float attack, float release)
    {
        float level = MathF.Abs(input);
        _envelope += (level - _envelope) * (level > _envelope ? attack : release);
        return 1f / (1f + 12f * amount * _envelope);
    }

    public static (float Attack, float Release) Coefficients(int sampleRate) =>
        (1f - MathF.Exp(-1f / (0.005f * sampleRate)), 1f - MathF.Exp(-1f / (0.25f * sampleRate)));
}
