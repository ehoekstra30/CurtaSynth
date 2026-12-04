using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>Low-frequency oscillator, stepped at control rate. Output is bipolar −1..1.</summary>
internal struct Lfo(uint seed)
{
    private double _phase;
    private float _from, _to; // random targets for sample & hold / drift
    private Rng _rng = new(seed);

    public readonly float Phase => (float)_phase;

    public void Reset()
    {
        _phase = 0;
        _from = _rng.NextBipolar();
        _to = _rng.NextBipolar();
    }

    /// <summary>Advances by <paramref name="cycles"/> and returns the value at the new phase (plus <paramref name="offset"/>).</summary>
    public float Next(double cycles, LfoShape shape, float offset)
    {
        _phase += cycles;
        if (_phase >= 1)
        {
            _phase -= Math.Floor(_phase);
            _from = _to;
            _to = _rng.NextBipolar();
        }
        return Value(shape, offset);
    }

    /// <summary>Jumps to a phase set by the tempo clock (tempo-synced, free-running LFOs) and returns the value.</summary>
    public float SyncTo(double phase, LfoShape shape, float offset)
    {
        phase -= Math.Floor(phase);
        if (phase < _phase) // wrapped: next random segment
        {
            _from = _to;
            _to = _rng.NextBipolar();
        }
        _phase = phase;
        return Value(shape, offset);
    }

    private readonly float Value(LfoShape shape, float offset)
    {

        double p = _phase + offset;
        p -= Math.Floor(p);
        return shape switch
        {
            LfoShape.Sine => SineTable.Sin(p),
            LfoShape.Triangle => (float)(p < 0.25 ? 4 * p : p < 0.75 ? 2 - 4 * p : 4 * p - 4),
            LfoShape.RampUp => (float)(2 * p - 1),
            LfoShape.RampDown => (float)(1 - 2 * p),
            LfoShape.Square => p < 0.5 ? 1f : -1f,
            LfoShape.SampleHold => _from,
            LfoShape.Drift => _from + (_to - _from) * (0.5f - 0.5f * SineTable.CosPi(_phase)), // cosine-eased glide between random points
            _ => 0f,
        };
    }
}
