namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>Circular delay buffer with fractional (linear-interpolated) reads. Power-of-two sized.</summary>
internal sealed class DelayLine
{
    private readonly float[] _buffer;
    private readonly int _mask;
    private int _write;

    public DelayLine(int minLength)
    {
        int size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(4, minLength + 2));
        _buffer = new float[size];
        _mask = size - 1;
    }

    public int MaxDelay => _buffer.Length - 2;

    public void Clear() => Array.Clear(_buffer);

    public void Write(float x)
    {
        _buffer[_write] = x;
        _write = (_write + 1) & _mask;
    }

    /// <summary>Sample written <paramref name="delay"/> samples ago (≥ 1).</summary>
    public float Read(float delay)
    {
        float d = Math.Clamp(delay, 1f, MaxDelay);
        float pos = _write - d;
        int i = (int)MathF.Floor(pos);
        float frac = pos - i;
        float a = _buffer[i & _mask], b = _buffer[(i + 1) & _mask];
        return a + (b - a) * frac;
    }

    public float Read(int delay) => _buffer[(_write - delay) & _mask];
}
