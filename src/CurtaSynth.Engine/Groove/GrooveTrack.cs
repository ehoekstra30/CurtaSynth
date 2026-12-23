using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp;

namespace CurtaSynth.Engine.Groove;

/// <summary>Where a track writes its chunk: the dry mix and the two sends.</summary>
internal readonly ref struct GrooveBuses(Span<float> l, Span<float> r, Span<float> spaceL, Span<float> spaceR, Span<float> echoL, Span<float> echoR)
{
    public readonly Span<float> L = l, R = r, SpaceL = spaceL, SpaceR = spaceR, EchoL = echoL, EchoR = echoR;
}

/// <summary>
/// One GROOVE track: its sequencer position, active parameter locks and its sound:
/// machine → bit/rate crush → drive → filter (with its envelope) → level → pan → mix and sends.
/// Monophonic (each hit chokes the last, like a drum machine), except PATCH, whose synth has
/// its own voices.
/// </summary>
internal sealed class GrooveTrack(int rate, int index)
{
    private const int Chunk = SynthEngine.ControlBlock;
    private const float SynthTailSeconds = 8f;
    private const int MaxNotes = 8;

    private readonly float[] _now = new float[GrooveMachines.ParamCount]; // the track's settings + locks + LFO
    private GrooveLock[]? _locks;
    private GrooveVoice _voiceA = new((uint)(0x7A31 + index * 131)), _voiceB = new((uint)(0x1C57 + index * 193));
    private bool _useB;
    private Rng _rng = new((uint)(0xC0DE + index * 7919));

    // Sequencer
    private long _next;                 // the next step to play, counted from the pattern's start
    private int _retrigLeft, _retrigCount;
    private double _retrigNext, _retrigGap;
    private int _retrigNote;
    private float _retrigVelocity;

    /// <summary>Whether the track's last condition passed (PRE, and NEI on the track below).</summary>
    public bool LastCondition { get; private set; }

    /// <summary>The beat a key last played the track, so recording doesn't double the step it just wrote.</summary>
    private double _keyBeat = double.NegativeInfinity;

    // Sound
    private Lfo _lfo = new((uint)(0x5EED + index * 57));
    private float _filterEnv;
    private bool _filterRising;
    private VoiceFilter _filter;
    private float _heldL, _heldR, _holdPhase;
    private float _gainL, _gainR, _space, _echo;
    private bool _silent = true;
    private readonly float[] _l = new float[Chunk], _r = new float[Chunk], _synthBuffer = new float[Chunk * 2];

    // PATCH
    private SynthEngine? _synth;
    private readonly int[] _notes = new int[MaxNotes];
    private int _noteCount, _keysDown;
    private double _notesEnd;           // beat
    private double _synthTail;          // seconds

    public float Peak { get; private set; }

    public bool Sounding => _voiceA.Active || _voiceB.Active || _synthTail > 0;

    /// <summary>The pattern starts (again) from its first step.</summary>
    public void Rewind()
    {
        _next = 0;
        _retrigLeft = 0;
    }

    public void Play()
    {
        Rewind();
        LastCondition = false;
        _lfo.Reset();
        _keyBeat = double.NegativeInfinity;
    }

    public void Stop()
    {
        _retrigLeft = 0;
        _locks = null;
        _voiceA.Choke(rate, 0.05f);
        _voiceB.Choke(rate, 0.05f);
        ReleaseNotes();
    }

    /// <summary>The patch changed: the old synth goes quiet and the new one takes over.</summary>
    public void UseSynth(SynthEngine? synth)
    {
        if (ReferenceEquals(synth, _synth)) return;
        _synth = synth;
        _noteCount = _keysDown = 0;
        _synthTail = 0;
    }

    public double StepTime(long k, GrooveLaneSnapshot lane, GrooveTrackSnapshot track, double start, float swing)
    {
        double step = LaneSpeeds.StepBeats(lane.Speed);
        float micro = lane.Steps[(int)(k % lane.Length)].Get(GrooveParam.Micro, track.Params);
        return start + (k + micro + ((k & 1) == 1 ? (swing - 0.5f) * 2f : 0f)) * step;
    }

    /// <summary>
    /// Plays every step and retrig due before beat <paramref name="to"/>. <paramref name="from"/> is
    /// the chunk's first beat. <paramref name="changeAt"/>: the pattern ends there, so a step after
    /// it that is nudged early doesn't play.
    /// </summary>
    public void Advance(GrooveSnapshot s, GroovePatternSnapshot pattern, double patternStart, double from, double to, double changeAt,
        double beatsPerSample, bool fill, bool neighbor, bool recording)
    {
        GrooveLaneSnapshot lane = pattern.Lanes[index];
        GrooveTrackSnapshot track = s.Track[index];
        double stepBeats = LaneSpeeds.StepBeats(lane.Speed);
        while (true)
        {
            double time = StepTime(_next, lane, track, patternStart, s.Swing);
            bool step = time < to && patternStart + _next * stepBeats < changeAt - 1e-6;
            bool retrig = _retrigLeft > 0 && _retrigNext < to && (!step || _retrigNext < time);
            if (retrig)
            {
                int done = _retrigCount - _retrigLeft;
                float fade = _now[(int)GrooveParam.RetrigFade], at = done / (float)Math.Max(1, _retrigCount - 1);
                // FADE below 0 dies away over the repeats; above 0 it builds up to them.
                float gain = fade < 0 ? 1f + fade * at : 1f - fade * (1f - at);
                Hit(track, _retrigNote, _retrigVelocity * gain, Offset(_retrigNext), _retrigNext, Math.Min(_retrigGap, GateBeats(stepBeats)), s.Tempo);
                _retrigLeft--;
                _retrigNext += _retrigGap;
                continue;
            }
            if (!step) return;
            Step(lane, track, s, time, stepBeats);
            _next++;
        }

        int Offset(double time) => Math.Clamp((int)((time - from) / beatsPerSample), 0, Chunk - 1);

        void Step(GrooveLaneSnapshot l, GrooveTrackSnapshot t, GrooveSnapshot snapshot, double time, double beats)
        {
            ref readonly GrooveStepSnapshot st = ref l.Steps[(int)(_next % l.Length)];
            if (!st.On)
            {
                if (st.Locks is { Length: > 0 }) _locks = st.Locks; // locks alone change what's playing
                return;
            }
            if (t.Mute || (recording && Math.Abs(time - _keyBeat) < 0.55 * beats)) return;
            TrigCondition condition = TrigCondition.All[Math.Clamp((int)st.Get(GrooveParam.Condition, t.Params), 0, TrigCondition.All.Length - 1)];
            if (condition.Kind != TrigConditionKind.Always)
            {
                bool pass = Passes(condition, _next / l.Length, fill, neighbor);
                // PRE repeats the last real answer rather than becoming one.
                if (condition.Kind is not (TrigConditionKind.Previous or TrigConditionKind.NotPrevious)) LastCondition = pass;
                if (!pass) return;
            }
            _locks = st.Locks;
            Overlay(t);
            int note = (int)_now[(int)GrooveParam.Note];
            float velocity = _now[(int)GrooveParam.Velocity];
            int repeat = Math.Clamp((int)_now[(int)GrooveParam.RetrigRate], 0, Retrigs.Beats.Length - 1);
            _retrigLeft = 0;
            if (repeat > 0)
            {
                _retrigGap = Retrigs.Beats[repeat];
                _retrigCount = Math.Max(1, (int)_now[(int)GrooveParam.RetrigCount]);
                _retrigLeft = _retrigCount;
                _retrigNext = time;
                _retrigNote = note;
                _retrigVelocity = velocity;
                return; // the first of them is due right now: the loop plays it
            }
            Hit(t, note, velocity, Offset(time), time, GateBeats(beats), snapshot.Tempo);
        }
    }

    private double GateBeats(double stepBeats) => Math.Max(0.05f, _now[(int)GrooveParam.Gate]) * stepBeats;

    private bool Passes(TrigCondition c, long round, bool fill, bool neighbor) => c.Kind switch
    {
        TrigConditionKind.Percent => _rng.NextFloat() * 100f < c.A,
        TrigConditionKind.Fill => fill,
        TrigConditionKind.NotFill => !fill,
        TrigConditionKind.Previous => LastCondition,
        TrigConditionKind.NotPrevious => !LastCondition,
        TrigConditionKind.Neighbor => neighbor,
        TrigConditionKind.NotNeighbor => !neighbor,
        TrigConditionKind.First => round == 0,
        TrigConditionKind.NotFirst => round != 0,
        TrigConditionKind.Ratio => round % c.B == c.A - 1,
        _ => true,
    };

    /// <summary>A key or pad plays the track with its own settings (no locks).</summary>
    public void Key(GrooveTrackSnapshot track, int note, float velocity, bool on, double beat)
    {
        if (on)
        {
            _keyBeat = beat;
            _retrigLeft = 0;
            _locks = null;
            Overlay(track);
        }
        if (track.Machine == GrooveMachine.Patch)
        {
            if (_synth is null) return;
            int root = note + (int)MathF.Round(track.Params[(int)GrooveParam.Tune]);
            foreach (int offset in Harmony.ChordNotes(Chord(track.Params[(int)GrooveParam.Src1])))
            {
                int n = Math.Clamp(root + offset, 0, 127);
                _synth.SendRealtime(on ? EngineCommand.NoteOn(n, velocity) : EngineCommand.NoteOff(n));
            }
            _keysDown = Math.Max(0, _keysDown + (on ? 1 : -1));
            _synthTail = SynthTailSeconds;
            if (on) StartFilterEnvelope();
            return;
        }
        if (on) StartVoice(track, note, velocity, 0, double.PositiveInfinity);
        else
        {
            _voiceA.Release(note);
            _voiceB.Release(note);
        }
    }

    private static ChordType Chord(float value) => (ChordType)Math.Clamp((int)value, 0, Harmony.ChordCodes.Length - 1);

    private void Hit(GrooveTrackSnapshot track, int note, float velocity, int offset, double beat, double gateBeats, float tempo)
    {
        if (track.Machine != GrooveMachine.Patch)
        {
            StartVoice(track, note, velocity, offset, gateBeats * 60 / tempo * rate);
            return;
        }
        if (_synth is null) return;
        ReleaseNotes();
        int root = note + (int)MathF.Round(_now[(int)GrooveParam.Tune]);
        foreach (int interval in Harmony.ChordNotes(Chord(_now[(int)GrooveParam.Src1])))
        {
            if (_noteCount == MaxNotes) break;
            int n = Math.Clamp(root + interval, 0, 127);
            _synth.SendRealtime(EngineCommand.NoteOn(n, velocity));
            _notes[_noteCount++] = n;
        }
        _notesEnd = beat + gateBeats;
        _synthTail = SynthTailSeconds;
        StartFilterEnvelope();
    }

    private void StartVoice(GrooveTrackSnapshot track, int note, float velocity, int offset, double hold)
    {
        float fixedHold = _now[(int)GrooveParam.AmpHold];
        if (fixedHold > 0f) hold = fixedHold * rate; // HOLD as a time, however long the trig or key
        ref GrooveVoice old = ref (_useB ? ref _voiceB : ref _voiceA);
        float glideFrom = old.Pitch;
        old.Choke(rate);
        _useB = !_useB;
        ref GrooveVoice voice = ref (_useB ? ref _voiceB : ref _voiceA);
        voice.Start(track.Machine, track.Sample, track.SampleRoot, note, velocity, offset, hold, glideFrom, _now);
        StartFilterEnvelope();
    }

    private void StartFilterEnvelope()
    {
        _filterEnv = 0f;
        _filterRising = true;
        if (_now[(int)GrooveParam.LfoMode] >= 0.5f) _lfo.Reset(); // TRIG: the LFO starts over with the sound
    }

    private void ReleaseNotes()
    {
        for (int i = 0; i < _noteCount; i++) _synth?.SendRealtime(EngineCommand.NoteOff(_notes[i]));
        _noteCount = 0;
    }

    /// <summary>The track's settings with the active locks on top.</summary>
    private void Overlay(GrooveTrackSnapshot track)
    {
        track.Params.CopyTo(_now.AsSpan());
        if (_locks is { } locks)
            foreach (GrooveLock l in locks) _now[(int)l.Param] = l.Value;
    }

    private void ApplyLfo(int n, double beat, float tempo)
    {
        float depth = _now[(int)GrooveParam.LfoDepth];
        double cycleBeats = NoteDivisions.BeatsOf((int)_now[(int)GrooveParam.LfoRate]);
        var shape = (LfoShape)(int)_now[(int)GrooveParam.LfoShape];
        float phase = _now[(int)GrooveParam.LfoPhase];
        bool free = _now[(int)GrooveParam.LfoMode] < 0.5f && beat > 0;
        float v = free ? _lfo.SyncTo(beat / cycleBeats, shape, phase) : _lfo.Next(n * tempo / 60.0 / rate / cycleBeats, shape, phase);
        if (depth == 0) return;
        int slot = Math.Clamp((int)_now[(int)GrooveParam.LfoDest], 0, GrooveMachines.LfoDests.Length - 1);
        GrooveParam dest = GrooveMachines.LfoDests[slot];
        ref float target = ref _now[(int)dest];
        target = dest switch
        {
            GrooveParam.Tune => target + v * depth * 12f,
            GrooveParam.Cutoff => target * MathF.Pow(2f, v * depth * 4f),
            GrooveParam.Pan => Math.Clamp(target + v * depth, -1f, 1f),
            _ => Math.Clamp(target + v * depth, 0f, 1f),
        };
    }

    /// <summary>Renders one chunk (at most <see cref="SynthEngine.ControlBlock"/> samples) into the buses.</summary>
    /// <returns>Whether the track made sound.</returns>
    public bool Render(GrooveTrackSnapshot track, int n, double beat, bool playing, float tempo, in GrooveBuses bus)
    {
        Peak = 0f;
        if (_noteCount > 0 && (beat >= _notesEnd || !playing)) ReleaseNotes();
        if (!Sounding)
        {
            _silent = true;
            return false;
        }
        Overlay(track);
        ApplyLfo(n, playing ? beat : 0, tempo);

        Span<float> l = _l.AsSpan(0, n), r = _r.AsSpan(0, n);
        l.Clear();
        r.Clear();
        _voiceA.Render(_now, rate, l, r);
        _voiceB.Render(_now, rate, l, r);
        if (_synthTail > 0 && _synth is { } synth)
        {
            Span<float> stereo = _synthBuffer.AsSpan(0, n * 2);
            synth.Render(stereo, 2);
            for (int i = 0; i < n; i++)
            {
                l[i] += stereo[i * 2];
                r[i] += stereo[i * 2 + 1];
            }
            if (_noteCount == 0 && _keysDown == 0) _synthTail -= n / (double)rate;
        }

        Crush(l, r);
        Overdrive(l, r);
        Filter(l, r, n);

        float level = _now[(int)GrooveParam.Level];
        var (panL, panR) = Panning.Gains(_now[(int)GrooveParam.Pan]);
        float gl = level * panL, gr = level * panR, space = _now[(int)GrooveParam.Space], echo = _now[(int)GrooveParam.Echo];
        if (_silent)
        {
            // From silence there's nothing to smooth, and a ramp would soften the hit's attack.
            (_gainL, _gainR, _space, _echo) = (gl, gr, space, echo);
            _silent = false;
        }
        float ramp = 1f / n, dl = (gl - _gainL) * ramp, dr = (gr - _gainR) * ramp, ds = (space - _space) * ramp, de = (echo - _echo) * ramp;
        float peak = 0f;
        for (int i = 0; i < n; i++)
        {
            _gainL += dl; _gainR += dr; _space += ds; _echo += de;
            float a = l[i] * _gainL, b = r[i] * _gainR;
            bus.L[i] += a; bus.R[i] += b;
            bus.SpaceL[i] += a * _space; bus.SpaceR[i] += b * _space;
            bus.EchoL[i] += a * _echo; bus.EchoR[i] += b * _echo;
            peak = MathF.Max(peak, MathF.Max(MathF.Abs(a), MathF.Abs(b)));
        }
        _gainL = gl; _gainR = gr; _space = space; _echo = echo;
        Peak = peak;
        return true;
    }

    private void Crush(Span<float> l, Span<float> r)
    {
        float bits = _now[(int)GrooveParam.Bits], reduce = _now[(int)GrooveParam.RateCrush];
        if (reduce > 0f)
        {
            float step = MathF.Pow(2f, -6.5f * reduce); // down to about 1/90 of the sample rate
            for (int i = 0; i < l.Length; i++)
            {
                _holdPhase += step;
                if (_holdPhase >= 1f)
                {
                    _holdPhase -= 1f;
                    _heldL = l[i];
                    _heldR = r[i];
                }
                l[i] = _heldL;
                r[i] = _heldR;
            }
        }
        if (bits < 16f)
        {
            float levels = MathF.Pow(2f, bits - 1f), inverse = 1f / levels;
            for (int i = 0; i < l.Length; i++)
            {
                l[i] = MathF.Round(l[i] * levels) * inverse;
                r[i] = MathF.Round(r[i] * levels) * inverse;
            }
        }
    }

    private void Overdrive(Span<float> l, Span<float> r)
    {
        float drive = _now[(int)GrooveParam.Drive];
        if (drive <= 0f) return;
        float gain = 1f + drive * drive * 24f, make = 0.5f / MathF.Tanh(0.5f * gain); // 0.5 in stays 0.5 out
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = MathF.Tanh(l[i] * gain) * make;
            r[i] = MathF.Tanh(r[i] * gain) * make;
        }
    }

    private void Filter(Span<float> l, Span<float> r, int n)
    {
        float attack = _now[(int)GrooveParam.FilterAttack], decay = _now[(int)GrooveParam.FilterDecay];
        if (_filterRising)
        {
            _filterEnv += attack <= 0.001f ? 1f : n / (attack * rate);
            if (_filterEnv >= 1f) { _filterEnv = 1f; _filterRising = false; }
        }
        else _filterEnv *= MathF.Exp(-5f * n / (MathF.Max(decay, 0.002f) * rate));

        float cutoff = _now[(int)GrooveParam.Cutoff] * MathF.Pow(2f, _now[(int)GrooveParam.FilterEnv] * 6f * _filterEnv);
        var type = (GrooveFilter)(int)_now[(int)GrooveParam.FilterType];
        float resonance = _now[(int)GrooveParam.Resonance];
        bool lowPass = type is GrooveFilter.LowPass12 or GrooveFilter.LowPass24;
        if ((lowPass && cutoff >= 18000f) || (type == GrooveFilter.HighPass && cutoff <= 25f)) return; // wide open
        var c = new SvfCoefficients(cutoff, resonance * 0.95f, rate);
        FilterType kind = type switch
        {
            GrooveFilter.LowPass24 => FilterType.LowPass24,
            GrooveFilter.BandPass => FilterType.BandPass,
            GrooveFilter.HighPass => FilterType.HighPass,
            _ => FilterType.LowPass12,
        };
        for (int i = 0; i < n; i++)
        {
            l[i] = Ceiling(_filter.ProcessLeft(l[i], c, kind));
            r[i] = Ceiling(_filter.ProcessRight(r[i], c, kind));
        }
    }

    /// <summary>Untouched up to full scale, then bends towards 2: high RESO can ring 20 times louder than its input.</summary>
    private static float Ceiling(float x) => x > 1f ? 1f + MathF.Tanh(x - 1f) : x < -1f ? -1f + MathF.Tanh(x + 1f) : x;
}
