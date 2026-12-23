using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp.Fx;

namespace CurtaSynth.Engine.Groove;

/// <summary>
/// Plays a groove: the pattern clock (queueing, chains, fills), eight <see cref="GrooveTrack"/>s,
/// the shared SPACE and ECHO buses, DUCK (track 1 pushes everything else down) and a bus
/// compressor. Runs on the audio thread, or on a worker for exports. Doesn't allocate.
/// </summary>
internal sealed class GroovePlayer : IAudioMixIn
{
    private const int Chunk = SynthEngine.ControlBlock;
    private const double BusTailSeconds = 12;

    /// <summary>A snapshot plus the synth built for each PATCH track.</summary>
    internal sealed record Published(GrooveSnapshot Groove, SynthEngine?[] Synths);

    private readonly record struct KeyEvent(int Track, int Note, float Velocity, bool On);

    private readonly int _rate;
    private readonly GrooveTrack[] _tracks;
    private readonly SpscQueue<KeyEvent> _keys = new(128), _midiKeys = new(128); // one per producer: the UI, MIDI
    private readonly float[] _kickL = new float[Chunk], _kickR = new float[Chunk], _mixL = new float[Chunk], _mixR = new float[Chunk];
    private readonly float[] _spL = new float[Chunk], _spR = new float[Chunk], _ecL = new float[Chunk], _ecR = new float[Chunk];
    private readonly float[] _scope = new float[Chunk];
    private readonly float[] _levels = new float[GrooveSnapshot.Tracks];
    private readonly Reverb _space;
    private readonly StereoDelay _echo;
    private Published? _published;
    private bool _wantPlaying, _playing, _recording;
    private int _queued = -1, _selected, _cueFill;

    // Pattern clock, in beats since PLAY
    private double _beat, _patternStart, _cycleEnd, _cycle;
    private int _pattern, _chainAt;
    private bool _fill;
    private double _busTail;
    private float _duck, _compEnv, _gain = 1f, _duckGain = 1f;

    public GroovePlayer(int rate)
    {
        _rate = rate;
        _tracks = [.. Enumerable.Range(0, GrooveSnapshot.Tracks).Select(i => new GrooveTrack(rate, i))];
        _space = new Reverb(rate) { Mix = 1f, WetOnly = true, Damp = 0.5f, Predelay = 0.012f };
        _echo = new StereoDelay(rate) { Mix = 1f, WetOnly = true, Tone = 4500f, Mode = DelayMode.PingPong };
        for (int i = 0; i < GrooveSnapshot.Tracks; i++) Monitor.Publish(i, -1, 0);
    }

    public GrooveMonitor Monitor { get; } = new();
    public bool IsPlaying => Volatile.Read(ref _wantPlaying);

    /// <summary>No step at or after this beat plays (exports: then the tail rings out).</summary>
    public double EndBeat { get; init; } = double.MaxValue;

    public bool Recording { set => Volatile.Write(ref _recording, value); }

    public void Publish(Published p) => Volatile.Write(ref _published, p);
    public void Play() => Volatile.Write(ref _wantPlaying, true);
    public void Stop() => Volatile.Write(ref _wantPlaying, false);
    public void CueFill()
    {
        Volatile.Write(ref _cueFill, 1);
        Monitor.Fill = 1;
    }

    public void Select(int pattern)
    {
        pattern = Math.Clamp(pattern, 0, GrooveSnapshot.Patterns - 1);
        if (IsPlaying)
        {
            Monitor.Queued = pattern;
            Volatile.Write(ref _queued, pattern);
            return;
        }
        Volatile.Write(ref _selected, pattern);
        Monitor.Pattern = pattern;
    }

    public void Key(int track, int note, float velocity, bool on, bool midi)
    {
        if ((uint)track < GrooveSnapshot.Tracks) (midi ? _midiKeys : _keys).TryEnqueue(new KeyEvent(track, note, velocity, on));
    }

    public void MixInto(Span<float> left, Span<float> right)
    {
        if (Volatile.Read(ref _published) is not { } p) return;
        GrooveSnapshot s = p.Groove;
        for (int i = 0; i < _tracks.Length; i++) _tracks[i].UseSynth(p.Synths[i]);

        bool want = Volatile.Read(ref _wantPlaying);
        if (want && !_playing) Start(s);
        else if (!want && _playing) StopTracks();
        _playing = want;

        while (_keys.TryDequeue(out KeyEvent k)) _tracks[k.Track].Key(s.Track[k.Track], k.Note, k.Velocity, k.On, _beat);
        while (_midiKeys.TryDequeue(out KeyEvent k)) _tracks[k.Track].Key(s.Track[k.Track], k.Note, k.Velocity, k.On, _beat);

        bool sounding = _playing;
        foreach (GrooveTrack t in _tracks) sounding |= t.Sounding;
        if (sounding) _busTail = BusTailSeconds;
        Array.Clear(_levels);
        if (_busTail > 0)
        {
            _space.Decay = s.SpaceDecay;
            _space.Size = s.SpaceSize;
            _echo.Time = MathF.Min(NoteDivisions.Seconds(s.EchoDivision, s.Tempo), StereoDelay.MaxSeconds);
            _echo.Feedback = s.EchoFeedback;
            for (int at = 0; at < left.Length; at += Chunk)
            {
                int n = Math.Min(Chunk, left.Length - at);
                Render(s, left.Slice(at, n), right.Slice(at, n));
            }
            _busTail -= left.Length / (double)_rate;
        }
        PublishState(s);
    }

    private void Start(GrooveSnapshot s)
    {
        _beat = _patternStart = 0;
        _chainAt = 0;
        _pattern = s.Chain.Length > 0 ? s.Chain[0] : Volatile.Read(ref _selected);
        _cycleEnd = _cycle = CycleBeats(s);
        _fill = Interlocked.Exchange(ref _cueFill, 0) != 0;
        foreach (GrooveTrack t in _tracks) t.Play();
    }

    private void StopTracks()
    {
        foreach (GrooveTrack t in _tracks) t.Stop();
        _fill = false;
        Volatile.Write(ref _cueFill, 0);
        Volatile.Write(ref _queued, -1);
    }

    private double CycleBeats(GrooveSnapshot s) => Math.Clamp(s.Pattern[_pattern].Length, 1, GrooveSnapshot.MaxSteps) * 0.25;

    /// <summary>The pattern that follows the playing one (itself, unless one is queued or a chain says so).</summary>
    private int NextPattern(GrooveSnapshot s)
    {
        int queued = Volatile.Read(ref _queued);
        if (queued >= 0) return queued;
        return s.Chain.Length > 0 ? s.Chain[NextLink(s)] : _pattern;
    }

    /// <summary>Where the chain goes next: its start, when it was switched on while another pattern played.</summary>
    private int NextLink(GrooveSnapshot s) =>
        _chainAt < s.Chain.Length && s.Chain[_chainAt] == _pattern ? (_chainAt + 1) % s.Chain.Length : 0;

    private void Render(GrooveSnapshot s, Span<float> outL, Span<float> outR)
    {
        int n = outL.Length;
        double beatsPerSample = s.Tempo / 60.0 / _rate, end = _beat + n * beatsPerSample;
        if (_playing) Sequence(s, end, beatsPerSample);

        Span<float> mixL = _mixL.AsSpan(0, n), mixR = _mixR.AsSpan(0, n), kickL = _kickL.AsSpan(0, n), kickR = _kickR.AsSpan(0, n);
        Span<float> spL = _spL.AsSpan(0, n), spR = _spR.AsSpan(0, n), ecL = _ecL.AsSpan(0, n), ecR = _ecR.AsSpan(0, n);
        mixL.Clear(); mixR.Clear(); kickL.Clear(); kickR.Clear(); spL.Clear(); spR.Clear(); ecL.Clear(); ecR.Clear();
        for (int i = 0; i < _tracks.Length; i++)
        {
            var bus = i == 0 ? new GrooveBuses(kickL, kickR, spL, spR, ecL, ecR) : new GrooveBuses(mixL, mixR, spL, spR, ecL, ecR);
            _tracks[i].Render(s.Track[i], n, _beat, _playing, s.Tempo, bus);
            _levels[i] = MathF.Max(_levels[i], _tracks[i].Peak);
        }
        _space.Process(spL, spR);
        _echo.Process(ecL, ecR);

        // DUCK: track 1's level pushes everything else down; it recovers over ~150 ms.
        float kick = _tracks[0].Peak;
        _duck = kick > _duck ? kick : _duck * MathF.Exp(-n / (0.06f * _rate));
        float duckTo = 1f - s.Duck * MathF.Min(1f, _duck * 2f);
        float duckStep = (duckTo - _duckGain) / n;
        float peak = 0f;
        for (int i = 0; i < n; i++)
        {
            _duckGain += duckStep;
            mixL[i] = (mixL[i] + spL[i] + ecL[i]) * _duckGain + kickL[i];
            mixR[i] = (mixR[i] + spR[i] + ecR[i]) * _duckGain + kickR[i];
            peak = MathF.Max(peak, MathF.Max(MathF.Abs(mixL[i]), MathF.Abs(mixR[i])));
        }
        _duckGain = duckTo;

        float target = Compressor(peak, s.Compress, n) * s.Master, gainStep = (target - _gain) / n;
        Span<float> scope = _scope.AsSpan(0, n);
        for (int i = 0; i < n; i++)
        {
            _gain += gainStep;
            float a = mixL[i] * _gain, b = mixR[i] * _gain;
            outL[i] += a;
            outR[i] += b;
            scope[i] = 0.5f * (a + b);
        }
        _gain = target;
        Monitor.Scope.Write(scope);
        if (_playing) _beat = end;
    }

    /// <summary>COMP: one knob lowers the threshold (4:1) and makes up the level it takes away.</summary>
    private float Compressor(float peak, float amount, int n)
    {
        float tau = peak > _compEnv ? 0.004f : 0.12f;
        _compEnv += (peak - _compEnv) * (1f - MathF.Exp(-n / (tau * _rate)));
        if (amount <= 0f) return 1f;
        float threshold = -4f - 20f * amount, level = 20f * MathF.Log10(MathF.Max(_compEnv, 1e-5f));
        float reduction = MathF.Max(0f, level - threshold) * 0.75f;
        return MathF.Pow(10f, (-threshold * 0.4f - reduction) / 20f);
    }

    /// <summary>Plays the steps up to beat <paramref name="end"/>, changing pattern on the way if one ends.</summary>
    private void Sequence(GrooveSnapshot s, double end, double beatsPerSample)
    {
        bool recording = Volatile.Read(ref _recording);
        while (true)
        {
            // LENGTH was turned while playing: the pattern now ends at the next whole time round.
            double cycle = CycleBeats(s);
            if (cycle != _cycle)
            {
                _cycle = cycle;
                _cycleEnd = _patternStart + Math.Max(1, Math.Ceiling((end - _patternStart) / cycle)) * cycle;
            }
            int next = NextPattern(s);
            double to = Math.Min(Math.Min(end, _cycleEnd), EndBeat);
            double changeAt = Math.Min(next != _pattern ? _cycleEnd : double.MaxValue, EndBeat);
            GroovePatternSnapshot pattern = s.Pattern[_pattern];
            bool neighbor = false;
            foreach (GrooveTrack t in _tracks)
            {
                t.Advance(s, pattern, _patternStart, _beat, to, changeAt, beatsPerSample, _fill, neighbor, recording);
                neighbor = t.LastCondition;
            }
            if (_cycleEnd >= end) return;
            EndCycle(s, next);
        }
    }

    private void EndCycle(GrooveSnapshot s, int next)
    {
        if (Interlocked.CompareExchange(ref _queued, -1, next) != next && s.Chain.Length > 0) _chainAt = NextLink(s);
        if (next != _pattern)
        {
            _pattern = next;
            _patternStart = _cycleEnd;
            foreach (GrooveTrack t in _tracks) t.Rewind();
        }
        _cycle = CycleBeats(s);
        _cycleEnd += _cycle;
        _fill = Interlocked.Exchange(ref _cueFill, 0) != 0;
    }

    private void PublishState(GrooveSnapshot s)
    {
        for (int i = 0; i < _tracks.Length; i++) Monitor.PublishLevel(i, MathF.Max(_levels[i], Monitor.Level(i) * 0.85f));
        if (!_playing)
        {
            for (int i = 0; i < _tracks.Length; i++) Monitor.Publish(i, -1, 0);
            Monitor.Beat = 0;
            if (Volatile.Read(ref _wantPlaying)) return; // PLAY just pressed
            Monitor.Pattern = Volatile.Read(ref _selected);
            Monitor.Queued = -1;
            Monitor.Fill = Volatile.Read(ref _cueFill);
            return;
        }
        for (int i = 0; i < _tracks.Length; i++)
        {
            GrooveLaneSnapshot lane = s.Pattern[_pattern].Lanes[i];
            double position = Math.Max(0, (_beat - _patternStart) / LaneSpeeds.StepBeats(lane.Speed));
            Monitor.Publish(i, (int)((long)position % lane.Length), position);
        }
        Monitor.Beat = _beat;
        Monitor.Pattern = _pattern;
        Monitor.Queued = Volatile.Read(ref _queued);
        Monitor.Fill = _fill ? 2 : Volatile.Read(ref _cueFill);
    }
}
