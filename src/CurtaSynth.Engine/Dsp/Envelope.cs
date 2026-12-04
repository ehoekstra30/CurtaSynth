using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>Envelope parameters, shared by every voice using the envelope.</summary>
internal struct EnvelopeSettings
{
    public int SampleRate;
    public float Attack, Hold, Decay, Sustain, Release; // seconds, sustain 0..1
    public float AttackCurve, DecayCurve, ReleaseCurve; // -1..+1, see EnvelopeCurve
}

/// <summary>
/// AHDSR envelope with a shaped curve per segment.
/// - Each segment runs from the level it started at to its target, so retriggering or
///   releasing mid-segment never jumps.
/// - Times and curves are re-read every block (<see cref="Prepare"/>), so edits apply to
///   notes that are already playing.
/// - Curved segments use a multiplicative recurrence: one multiply per sample, no exp().
/// </summary>
internal struct Envelope
{
    private const double MinSeconds = 0.0005;
    private const float SustainGlide = 0.002f; // per-sample follow rate when sustain changes

    private EnvelopeStage _stage;
    private float _value;
    private float _start;      // level at the start of the current segment
    private double _progress;  // 0..1 through the current segment
    private double _inc;       // progress per sample
    private bool _linear;
    private double _acc;       // e^(k·progress)
    private double _accStep;   // e^(k·inc)
    private double _denom;     // e^k − 1

    public readonly EnvelopeStage Stage => _stage;
    public readonly bool IsActive => _stage != EnvelopeStage.Idle;
    public readonly bool IsGateOn => _stage is EnvelopeStage.Attack or EnvelopeStage.Hold or EnvelopeStage.Decay or EnvelopeStage.Sustain;
    public readonly float Value => _value;
    public readonly float Progress => (float)_progress;

    public void NoteOn(in EnvelopeSettings s) => Enter(EnvelopeStage.Attack, s);

    public void NoteOff(in EnvelopeSettings s)
    {
        if (IsGateOn) Enter(EnvelopeStage.Release, s);
    }

    /// <summary>Re-reads times and curves for the current segment, keeping its progress. Call once per block.</summary>
    public void Prepare(in EnvelopeSettings s)
    {
        if (_stage is EnvelopeStage.Attack or EnvelopeStage.Hold or EnvelopeStage.Decay or EnvelopeStage.Release)
            Configure(s);
    }

    public float Next(in EnvelopeSettings s)
    {
        switch (_stage)
        {
            case EnvelopeStage.Idle:
                return 0f;
            case EnvelopeStage.Sustain:
                _value += (s.Sustain - _value) * SustainGlide;
                return _value;
        }

        _progress += _inc;
        if (_progress >= 1.0)
        {
            _value = Target(s);
            Advance(s);
            return _value;
        }

        double shape;
        if (_linear)
        {
            shape = _progress;
        }
        else
        {
            _acc *= _accStep;
            shape = (_acc - 1.0) / _denom;
        }
        _value = _start + (Target(s) - _start) * (float)shape;
        return _value;
    }

    private readonly float Target(in EnvelopeSettings s) => _stage switch
    {
        EnvelopeStage.Attack or EnvelopeStage.Hold => 1f,
        EnvelopeStage.Decay => s.Sustain,
        _ => 0f,
    };

    private void Advance(in EnvelopeSettings s)
    {
        switch (_stage)
        {
            case EnvelopeStage.Attack: Enter(s.Hold > 0 ? EnvelopeStage.Hold : EnvelopeStage.Decay, s); break;
            case EnvelopeStage.Hold: Enter(EnvelopeStage.Decay, s); break;
            case EnvelopeStage.Decay: _stage = EnvelopeStage.Sustain; break;
            case EnvelopeStage.Release: _stage = EnvelopeStage.Idle; _value = 0f; break;
        }
    }

    private void Enter(EnvelopeStage stage, in EnvelopeSettings s)
    {
        _stage = stage;
        _start = _value;
        _progress = 0;
        Configure(s);
    }

    private void Configure(in EnvelopeSettings s)
    {
        (float seconds, float curve) = _stage switch
        {
            EnvelopeStage.Attack => (s.Attack, s.AttackCurve),
            EnvelopeStage.Hold => (s.Hold, 0f),
            EnvelopeStage.Decay => (s.Decay, s.DecayCurve),
            _ => (s.Release, s.ReleaseCurve),
        };
        _inc = 1.0 / (Math.Max(MinSeconds, seconds) * s.SampleRate);

        float k = EnvelopeCurve.Steepness(curve);
        _linear = EnvelopeCurve.IsLinear(k);
        if (!_linear)
        {
            _denom = Math.Exp(k) - 1.0;
            _acc = Math.Exp(k * _progress);
            _accStep = Math.Exp(k * _inc);
        }
    }
}
