using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp;

namespace CurtaSynth.Engine.Groove;

/// <summary>
/// One hit of a GROOVE track: the machine's synthesis (or sample playback) and its amp envelope.
/// Parameters are re-read every chunk, so locks, the LFO and knob turns reach a sounding hit.
/// PATCH tracks don't use it (their synth has its own voices).
/// </summary>
internal struct GrooveVoice(uint seed)
{
    private const float Silent = 1e-4f;
    private const float ChokeSeconds = 0.003f;   // how fast a hit gets out of the next one's way
    private const float MinAttackSeconds = 0.0004f;
    private const float ReleaseSeconds = 0.2f;   // a released key on a sound that would otherwise never end

    private Rng _rng = new(seed);
    private GrooveMachine _machine;
    private PreviewClip? _clip;
    private int _root, _note, _delay;
    private float _velocity;

    // Amp envelope: attack, hold (the trig's length, or a time), decay.
    private float _amp, _choke, _chokeStep;
    private bool _attacking, _live;
    private double _holdLeft;                     // samples

    // Synthesis state
    private double _time, _phase, _phase2, _pos;  // _time: seconds since the hit
    private float _body, _noiseEnv, _sweep;
    private Oscillator _osc1, _osc2, _sub;
    private Svf _f1, _f2;
    private Double4 _metalA, _metalB;
    private float _glideNote;

    public bool Active { get; private set; }

    /// <summary>The pitch the hit has reached (TONE), where the next one glides from.</summary>
    public readonly float Pitch => _glideNote;

    /// <param name="delay">Samples into the next chunk the hit starts at.</param>
    /// <param name="hold">Samples the trig lasts; infinity for a key held by hand.</param>
    public void Start(GrooveMachine machine, PreviewClip? clip, int root, int note, float velocity, int delay, double hold, float glideFrom, ReadOnlySpan<float> p)
    {
        _machine = machine;
        _clip = clip;
        _root = root;
        _note = note;
        _velocity = velocity;
        _delay = delay;
        _live = double.IsPositiveInfinity(hold);
        _holdLeft = hold;
        _amp = 0;
        _attacking = true;
        _choke = 1;
        _chokeStep = 0;
        _time = _phase = _phase2 = 0;
        _body = _noiseEnv = _sweep = 1;
        _osc1.Reset();
        _osc2.Reset(0.33);
        _sub.Reset();
        _f1.Reset();
        _f2.Reset();
        _glideNote = P(p, GrooveParam.Src5) > 0 && glideFrom > 0 ? glideFrom : note + P(p, GrooveParam.Tune);
        if (clip is not null)
        {
            float start = P(p, GrooveParam.Src1), end = P(p, GrooveParam.Src2);
            _pos = start * (clip.Left.Length - 1);
            if (end < start) _pos = Math.Max(0, _pos - 1);
        }
        Active = machine != GrooveMachine.Sample || clip is { Left.Length: > 3 };
    }

    public void Choke(int rate, float seconds = ChokeSeconds)
    {
        if (Active && _chokeStep == 0) _chokeStep = 1f / (seconds * rate);
    }

    /// <summary>A live key went up: the hit moves on from its hold.</summary>
    public void Release(int note)
    {
        if (_live && _note == note) _holdLeft = 0;
    }

    private static float P(ReadOnlySpan<float> p, GrooveParam param) => p[(int)param];

    /// <summary>Adds the hit to a chunk.</summary>
    public void Render(ReadOnlySpan<float> p, int rate, Span<float> l, Span<float> r)
    {
        if (!Active) return;
        int from = Math.Min(_delay, l.Length), n = l.Length - from;
        _delay -= from;
        if (n == 0) return;

        Span<float> a = stackalloc float[SynthEngine.ControlBlock], b = stackalloc float[SynthEngine.ControlBlock];
        a = a[..n];
        b = b[..n];
        bool stereo = false;
        bool alive = _machine switch
        {
            GrooveMachine.Kick => Kick(p, rate, a),
            GrooveMachine.Snare => Snare(p, rate, a),
            GrooveMachine.Clap => Clap(p, rate, a),
            GrooveMachine.Hat => Hat(p, rate, a),
            GrooveMachine.Perc => Perc(p, rate, a),
            GrooveMachine.Tone => Tone(p, rate, a),
            GrooveMachine.Sample => Sample(p, rate, a, b, out stereo),
            _ => false,
        };
        _time += n / (double)rate;

        float attack = 1f / (MathF.Max(P(p, GrooveParam.AmpAttack), MinAttackSeconds) * rate);
        float decaySeconds = P(p, GrooveParam.AmpDecay);
        bool endless = decaySeconds >= GrooveMachines.InfiniteDecay;
        if (endless && _live && (_machine == GrooveMachine.Tone || (_machine == GrooveMachine.Sample && P(p, GrooveParam.Src3) >= 0.5f)))
        {
            decaySeconds = ReleaseSeconds;
            endless = false;
        }
        float decay = endless ? 1f : Fall(decaySeconds / 5f, rate); // -43 dB at DECAY
        for (int i = 0; i < n; i++)
        {
            if (_attacking)
            {
                _amp += attack;
                if (_amp >= 1f) { _amp = 1f; _attacking = false; }
            }
            else if (_holdLeft > 0) _holdLeft--;
            else _amp *= decay;
            if (_chokeStep > 0) _choke = MathF.Max(0f, _choke - _chokeStep);
            float g = _amp * _choke * _velocity;
            l[from + i] += a[i] * g;
            r[from + i] += (stereo ? b[i] : a[i]) * g;
        }
        if (!alive || _choke <= 0f || (!_attacking && _amp < Silent)) Active = false;
    }

    /// <summary>Per-sample factor of an exponential fall with time constant <paramref name="tau"/> seconds.</summary>
    private static float Fall(float tau, int rate) => MathF.Exp(-1f / (MathF.Max(tau, 1e-4f) * rate));

    private readonly float Ratio(ReadOnlySpan<float> p) => MathF.Pow(2f, (_note - 60 + P(p, GrooveParam.Tune)) / 12f);

    /// <summary>A sine falling fast onto its pitch, pushed towards a square by SHAPE, with a noise CLICK in front.</summary>
    private bool Kick(ReadOnlySpan<float> p, int rate, Span<float> o)
    {
        float f0 = 50f * Ratio(p), sweep = P(p, GrooveParam.Src2), shape = 1f + P(p, GrooveParam.Src5) * 7f;
        float fall = Fall(0.035f * MathF.Pow(16f, P(p, GrooveParam.Src1)), rate);
        float sweepFall = Fall(0.004f + 0.06f * P(p, GrooveParam.Src3) * P(p, GrooveParam.Src3), rate);
        float click = P(p, GrooveParam.Src4) * 0.6f, clickFall = Fall(0.0015f, rate), norm = 1f / MathF.Tanh(shape);
        float depth = 14f * sweep * sweep;
        for (int i = 0; i < o.Length; i++)
        {
            float s = MathF.Tanh(SineTable.Sin(_phase) * shape) * norm * _body;
            _phase += Math.Min(f0 * (1f + depth * _sweep) / rate, 0.45);
            s += _rng.NextBipolar() * click * _noiseEnv;
            o[i] = s * 0.8f;
            _body *= fall;
            _sweep *= sweepFall;
            _noiseEnv *= clickFall;
        }
        return _body > Silent;
    }

    /// <summary>Two drum-head modes plus high-passed noise; SNAP balances them.</summary>
    private bool Snare(ReadOnlySpan<float> p, int rate, Span<float> o)
    {
        float f = 180f * Ratio(p), snap = P(p, GrooveParam.Src2), bend = P(p, GrooveParam.Src5) * 1.5f;
        float noiseFall = Fall(0.025f * MathF.Pow(12f, P(p, GrooveParam.Src1)), rate);
        float bodyFall = Fall(0.02f + 0.12f * P(p, GrooveParam.Src4), rate), bendFall = Fall(0.012f, rate);
        var hp = new SvfCoefficients(400f * MathF.Pow(16f, P(p, GrooveParam.Src3)), 0.2f, rate);
        float noise = 0.75f * snap, body = 0.75f * (1f - 0.6f * snap);
        for (int i = 0; i < o.Length; i++)
        {
            float b = (SineTable.Sin(_phase) + 0.6f * SineTable.Sin(_phase2)) * _body * body;
            double inc = Math.Min(f * (1f + bend * _sweep) / rate, 0.2);
            _phase += inc;
            _phase2 += inc * 1.83;
            o[i] = b + _f1.Process(_rng.NextBipolar(), hp, FilterType.HighPass) * _noiseEnv * noise;
            _body *= bodyFall;
            _noiseEnv *= noiseFall;
            _sweep *= bendFall;
        }
        return _body > Silent || _noiseEnv > Silent;
    }

    /// <summary>Band-passed noise in three quick bursts (SPREAD apart), then a tail.</summary>
    private bool Clap(ReadOnlySpan<float> p, int rate, Span<float> o)
    {
        var bp = new SvfCoefficients(600f * MathF.Pow(5f, P(p, GrooveParam.Src2)) * Ratio(p), 0.45f, rate);
        float gap = 0.005f + 0.015f * P(p, GrooveParam.Src3);
        float burstFall = Fall(gap * 0.35f, rate), tailFall = Fall(0.025f * MathF.Pow(12f, P(p, GrooveParam.Src1)), rate);
        for (int i = 0; i < o.Length; i++)
        {
            double t = _time + i / (double)rate;
            int burst = (int)(t / gap);
            if (burst > (int)_phase2 && burst <= 3) _noiseEnv = 1f; // the next clap
            _phase2 = Math.Min(burst, 3);
            o[i] = _f1.Process(_rng.NextBipolar(), bp, FilterType.BandPass) * _noiseEnv * 1.5f;
            _noiseEnv *= burst >= 3 ? tailFall : burstFall;
        }
        return _phase2 < 3 || _noiseEnv > Silent;
    }

    // An array, not a span literal: that allocates in builds without optimization.
    private static readonly float[] MetalHz = [205.3f, 304.4f, 369.6f, 522.7f, 540f, 800f];

    /// <summary>Six clashing square waves and noise (METAL balances them) through a steep high-pass.</summary>
    private bool Hat(ReadOnlySpan<float> p, int rate, Span<float> o)
    {
        float[] hz = MetalHz;
        float ratio = Ratio(p) * 1.6f, metal = P(p, GrooveParam.Src3);
        float fall = Fall(0.008f * MathF.Pow(70f, P(p, GrooveParam.Src1)), rate);
        var hp = new SvfCoefficients(2500f * MathF.Pow(5f, P(p, GrooveParam.Src2)), 0.15f, rate);
        for (int i = 0; i < o.Length; i++)
        {
            float squares = 0;
            for (int k = 0; k < hz.Length; k++)
            {
                ref double phase = ref (k < 4 ? ref _metalA[k] : ref _metalB[k - 4]);
                phase += hz[k] * ratio / rate;
                if (phase >= 1) phase -= Math.Floor(phase);
                squares += phase < 0.5 ? 1f : -1f;
            }
            float x = squares * 0.3f * metal + _rng.NextBipolar() * (1f - metal);
            x = _f2.Process(_f1.Process(x, hp, FilterType.HighPass), hp, FilterType.HighPass);
            o[i] = x * _body * 0.9f;
            _body *= fall;
        }
        return _body > Silent;
    }

    /// <summary>Two-operator FM: toms and blocks with little FM, bells and metal with more.</summary>
    private bool Perc(ReadOnlySpan<float> p, int rate, Span<float> o)
    {
        double inc = Math.Min(200f * Ratio(p) / rate, 0.4), modInc = Math.Min(inc * 0.5f * MathF.Pow(16f, P(p, GrooveParam.Src2)), 0.45);
        float fm = P(p, GrooveParam.Src3), index = fm * fm * 1.6f, noise = P(p, GrooveParam.Src5) * 0.6f;
        float fall = Fall(0.02f * MathF.Pow(40f, P(p, GrooveParam.Src1)), rate), modFall = Fall(0.004f * MathF.Pow(120f, P(p, GrooveParam.Src4)), rate);
        float noiseFall = Fall(0.012f, rate);
        for (int i = 0; i < o.Length; i++)
        {
            float mod = SineTable.Sin(_phase2) * index * _sweep;
            o[i] = (SineTable.Sin(_phase + mod) * _body + _rng.NextBipolar() * noise * _noiseEnv) * 0.7f;
            _phase += inc;
            _phase2 += modInc;
            _body *= fall;
            _sweep *= modFall;
            _noiseEnv *= noiseFall;
        }
        return _body > Silent;
    }

    /// <summary>Triangle → saw → pulse, an octave-down SUB, a DETUNEd second oscillator and noise. GLIDE slides from the last note.</summary>
    private bool Tone(ReadOnlySpan<float> p, int rate, Span<float> o)
    {
        float glide = P(p, GrooveParam.Src5), target = _note + P(p, GrooveParam.Tune);
        _glideNote = glide <= 0 ? target : _glideNote + (target - _glideNote) * (1f - MathF.Exp(-o.Length / (glide * 0.12f * rate)));
        float wave = P(p, GrooveParam.Src1) * 2f, width = 0.5f + 0.9f * (P(p, GrooveParam.Src4) - 0.5f);
        float detune = P(p, GrooveParam.Src3), sub = P(p, GrooveParam.Src2), noise = P(p, GrooveParam.Src6) * 0.5f;
        float tri = MathF.Max(0f, 1f - wave), pulse = MathF.Max(0f, wave - 1f), saw = 1f - tri - pulse;
        double inc = Math.Clamp(Tuning.NoteToHz(_glideNote) / rate, 1e-5, 0.45), inc2 = Math.Min(inc * MathF.Pow(2f, detune * 0.5f / 12f), 0.45);
        float second = detune > 0 ? 0.7f : 0f, norm = 0.55f / (1f + second * 0.7f + sub * 0.7f);
        for (int i = 0; i < o.Length; i++)
        {
            float s = Morph(ref _osc1, inc);
            if (second > 0) s += Morph(ref _osc2, inc2) * second;
            s += _sub.Next(Waveform.Square, inc * 0.5) * sub * 0.8f + _rng.NextBipolar() * noise;
            o[i] = s * norm;
        }
        return true;

        float Morph(ref Oscillator osc, double step)
        {
            if (wave <= 0f) return osc.Next(Waveform.Triangle, step);
            Oscillator at = osc, at2 = osc;                  // the same phase for every shape being blended
            float v = saw > 0 ? osc.Next(Waveform.Saw, step) * saw : 0f;
            if (tri > 0) v += at.Next(Waveform.Triangle, step) * tri;
            if (pulse > 0) v += at2.Next(Waveform.Square, step, width) * pulse;
            if (saw <= 0) osc = at2;
            return v;
        }
    }

    /// <summary>The track's file between START and END (END first = backwards), once or LOOPed.</summary>
    private bool Sample(ReadOnlySpan<float> p, int rate, Span<float> a, Span<float> b, out bool stereo)
    {
        float[] left = _clip!.Left;
        float[]? right = _clip.Right;
        stereo = right is not null;
        double last = left.Length - 1, start = P(p, GrooveParam.Src1) * last, end = P(p, GrooveParam.Src2) * last;
        bool loop = P(p, GrooveParam.Src3) >= 0.5f && Math.Abs(end - start) > 32;
        double step = _clip.SampleRate / (double)rate * Math.Pow(2, (_note - _root + P(p, GrooveParam.Tune)) / 12.0);
        bool backwards = end < start;
        for (int i = 0; i < a.Length; i++)
        {
            if (backwards ? _pos <= end : _pos >= end)
            {
                if (!loop)
                {
                    a[i..].Clear();
                    b[i..].Clear();
                    return false;
                }
                _pos = backwards ? start - (end - _pos) % (start - end) : start + (_pos - end) % (end - start);
            }
            int k = Math.Clamp((int)_pos, 0, left.Length - 2);
            float f = (float)(_pos - k);
            a[i] = left[k] + (left[k + 1] - left[k]) * f;
            if (right is not null) b[i] = right[k] + (right[k + 1] - right[k]) * f;
            _pos += backwards ? -step : step;
        }
        return true;
    }
}
