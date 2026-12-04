namespace CurtaSynth.Engine.Dsp;

/// <summary>One-pole parameter smoother, removes zipper noise from control changes.</summary>
internal struct Smoother
{
    private float _coeff;
    public float Current;
    public float Target;

    public Smoother(float initial, float timeMs, int sampleRate)
    {
        Current = Target = initial;
        _coeff = 1f - MathF.Exp(-1f / (timeMs * 0.001f * sampleRate));
    }

    public void Snap(float value) => Current = Target = value;

    public float Next()
    {
        Current += (Target - Current) * _coeff;
        return Current;
    }
}
