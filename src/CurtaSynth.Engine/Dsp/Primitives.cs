using System.Runtime.CompilerServices;

namespace CurtaSynth.Engine.Dsp;

/// <summary>Sine via a 4096-point table with linear interpolation: far cheaper than Math.Sin, plenty clean for FM.</summary>
internal static class SineTable
{
    private const int Size = 4096;
    private static readonly float[] Table = Build();

    private static float[] Build()
    {
        var t = new float[Size + 1];
        for (int i = 0; i <= Size; i++) t[i] = (float)Math.Sin(2 * Math.PI * i / Size);
        return t;
    }

    /// <summary>sin(2π·<paramref name="cycles"/>), any real input.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sin(double cycles)
    {
        double x = (cycles - Math.Floor(cycles)) * Size;
        int i = (int)x;
        float f = (float)(x - i);
        return Table[i] + (Table[i + 1] - Table[i]) * f;
    }

    /// <summary>cos(π·<paramref name="halfCycles"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CosPi(double halfCycles) => Sin(halfCycles * 0.5 + 0.25);
}

/// <summary>Equal-power panning, scaled so the centre position is unity gain on both channels.</summary>
internal static class Panning
{
    /// <param name="pan">−1 (left) .. +1 (right); clamped.</param>
    public static (float Left, float Right) Gains(float pan)
    {
        double p = (Math.Clamp(pan, -1f, 1f) + 1) * 0.125; // 0..0.25 cycles = 0..90°
        return (SineTable.Sin(p + 0.25) * MathF.Sqrt(2), SineTable.Sin(p) * MathF.Sqrt(2));
    }
}

/// <summary>xorshift32: tiny, allocation-free randomness for the audio thread.</summary>
internal struct Rng(uint seed)
{
    private uint _state = seed == 0 ? 0x9E3779B9u : seed;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Next()
    {
        uint x = _state;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        return _state = x;
    }

    /// <summary>0 ≤ value &lt; 1.</summary>
    public float NextFloat() => (Next() >> 8) * (1f / 16777216f);

    /// <summary>-1 ≤ value &lt; 1.</summary>
    public float NextBipolar() => NextFloat() * 2f - 1f;
}

[InlineArray(4)]
internal struct Float4 { private float _e0; }

[InlineArray(4)]
internal struct Double4 { private double _e0; }

[InlineArray(3)]
internal struct Lfo3 { private Lfo _e0; }
