using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp;
using CurtaSynth.Engine.Dsp.Fx;

namespace CurtaSynth.Engine.Create;

/// <summary>
/// Plays a CREATE project: up to 8 layers into two shared buses (SPACE = reverb,
/// ECHO = tempo-synced delay) and a master.
///
/// Per layer:
///   source (sample bed / scatter, or a synth engine driven by its step sequencer)
///   → filter → level × FOCUS → pan → master + sends.
///
/// FOCUS is "distance": at 1 a layer is close, loud and bright; towards 0 it gets quieter,
/// darker (the filter closes up to 5 octaves) and wetter (more SPACE). Up to 4 movers per
/// layer push any target with a slow shape (period in seconds).
///
/// The UI publishes immutable snapshots; everything here runs on the audio thread
/// (<see cref="MixInto"/>) or on an export thread (<see cref="RenderOffline"/>), without allocating.
/// </summary>
public sealed class ProjectPlayer : IAudioMixIn
{
    private const int MaxBlock = SynthEngine.MaxBlock;
    private const float FocusOctaves = 5f, FocusSpace = 0.6f, MinFocusGain = 0.15f;
    private const int MaxHits = 8;
    private const double HistorySeconds = 0.1;

    private readonly int _rate;
    private readonly LayerRuntime[] _layers = new LayerRuntime[ProjectSnapshot.Layers];
    private readonly float[] _mixL = new float[MaxBlock], _mixR = new float[MaxBlock];
    private readonly float[] _spaceL = new float[MaxBlock], _spaceR = new float[MaxBlock];
    private readonly float[] _echoL = new float[MaxBlock], _echoR = new float[MaxBlock];
    private readonly Reverb _space;
    private readonly StereoDelay _echo;
    private Published? _snapshot;

    /// <summary>A snapshot plus the synth built for each SYNTH layer's patch (index = layer).</summary>
    internal sealed record Published(ProjectSnapshot Project, SynthEngine?[] Synths);
    private bool _wantPlaying, _playing;
    private double _beat, _busTail;
    private const double BusTailSeconds = 12;

    public ProjectPlayer(int sampleRate)
    {
        _rate = sampleRate;
        _space = new Reverb(sampleRate) { Mix = 1f, WetOnly = true, Damp = 0.5f, Predelay = 0.03f };
        _echo = new StereoDelay(sampleRate) { Mix = 1f, WetOnly = true, Tone = 5000f, Mode = DelayMode.PingPong };
        for (int i = 0; i < _layers.Length; i++) _layers[i] = new LayerRuntime(sampleRate, (uint)(0x51ED + i * 977));
    }

    public LayerMonitor Monitor { get; } = new();

    /// <summary>Layer index to render alone (exports of stems), or −1 for all.</summary>
    public int Solo { get; set; } = -1;

    public bool IsPlaying => Volatile.Read(ref _wantPlaying);

    internal void Publish(Published snapshot) => Volatile.Write(ref _snapshot, snapshot);

    private readonly bool[] _held = new bool[ProjectSnapshot.Layers];

    /// <summary>Keys are down on this layer's synth (played live): render it even while stopped.</summary>
    internal void SetHeld(int layer, bool held) => Volatile.Write(ref _held[layer], held);

    public void Play() => Volatile.Write(ref _wantPlaying, true);
    public void Stop() => Volatile.Write(ref _wantPlaying, false);

    /// <summary>A key played on a SAMPLE layer (UI → audio).</summary>
    private readonly record struct KeyEvent(int Layer, int Note, float Velocity, bool On);
    private readonly SpscQueue<KeyEvent> _keys = new(128);

    /// <summary>
    /// The keyboard on a SAMPLE layer: plays the layer's sample at the key's pitch (C4 = as recorded),
    /// through the layer's filter, pan and sends, whether or not the scene plays. Single producer (the UI).
    /// </summary>
    internal void Key(int layer, int note, float velocity, bool on)
    {
        if ((uint)layer < ProjectSnapshot.Layers) _keys.TryEnqueue(new KeyEvent(layer, note, velocity, on));
    }

    public void MixInto(Span<float> left, Span<float> right)
    {
        if (Volatile.Read(ref _snapshot) is not { } p) return;
        while (_keys.TryDequeue(out KeyEvent k))
        {
            if (k.On) _layers[k.Layer].KeyOn(p.Project.Layer[k.Layer], k.Note, k.Velocity);
            else _layers[k.Layer].KeyOff(k.Note);
        }
        for (int offset = 0; offset < left.Length; offset += MaxBlock)
        {
            int n = Math.Min(MaxBlock, left.Length - offset);
            Process(p.Project, p.Synths, left.Slice(offset, n), right.Slice(offset, n));
        }
    }

    private void Process(ProjectSnapshot s, SynthEngine?[] synths, Span<float> outL, Span<float> outR)
    {
        int frames = outL.Length;
        bool want = Volatile.Read(ref _wantPlaying);
        if (want && !_playing) Start(s);
        else if (!want && _playing) StopLayers(s);
        _playing = want;

        Span<float> mixL = _mixL.AsSpan(0, frames), mixR = _mixR.AsSpan(0, frames);
        Span<float> spL = _spaceL.AsSpan(0, frames), spR = _spaceR.AsSpan(0, frames);
        Span<float> ecL = _echoL.AsSpan(0, frames), ecR = _echoR.AsSpan(0, frames);
        mixL.Clear(); mixR.Clear(); spL.Clear(); spR.Clear(); ecL.Clear(); ecR.Clear();

        bool any = false;
        for (int i = 0; i < _layers.Length; i++)
        {
            LayerSnapshot? layer = s.Layer[i];
            if (layer is null || layer.Type == LayerType.Off || (Solo >= 0 && Solo != i)) continue;
            any |= _layers[i].Render(layer, synths[i], Volatile.Read(ref _held[i]), s, _playing, _beat, i, mixL, mixR, spL, spR, ecL, ecR, Monitor);
        }

        // Buses run whenever something is sounding, so tails ring out after STOP.
        _space.Decay = s.SpaceDecay;
        _space.Size = s.SpaceSize;
        _echo.Time = NoteDivisions.Seconds(s.EchoDivision, s.Tempo);
        _echo.Feedback = s.EchoFeedback;
        // Buses keep running for a while after the last sound, so tails ring out after STOP,
        // then sleep (no reverb CPU while the project sits idle).
        if (any || _playing) _busTail = BusTailSeconds;
        if (_busTail > 0)
        {
            _space.Process(spL, spR);
            _echo.Process(ecL, ecR);
            _busTail -= frames / (double)_rate;
        }

        float master = s.Master;
        for (int i = 0; i < frames; i++)
        {
            outL[i] += (mixL[i] + spL[i] + ecL[i]) * master;
            outR[i] += (mixR[i] + spR[i] + ecR[i]) * master;
        }

        if (_playing) _beat += frames * s.Tempo / 60.0 / _rate;
        Monitor.PublishBeat(_playing ? _beat : 0);
    }

    private void Start(ProjectSnapshot s)
    {
        _beat = 0;
        for (int i = 0; i < _layers.Length; i++) _layers[i].Start(s.Layer[i], s);
    }

    private void StopLayers(ProjectSnapshot s)
    {
        for (int i = 0; i < _layers.Length; i++) _layers[i].Stop(s.Layer[i]);
    }

    /// <summary>One layer's moving parts: playheads, scatter hits, sequencer, movers, filter, level history.</summary>
    private sealed class LayerRuntime(int rate, uint seed)
    {
        private const int Chunk = 64;            // control rate: events and movers are evaluated per chunk
        private const float FadeSeconds = 0.05f;
        private const float TailSeconds = 8f;    // keep rendering a stopped synth this long, for its release and effects

        private struct Hit
        {
            public bool Active;
            public double Pos, Step;
            public float GainL, GainR;
            public PreviewClip Clip;
        }

        private readonly float[] _l = new float[MaxBlock], _r = new float[MaxBlock];
        private readonly float[] _synth = new float[Chunk * 2];
        private readonly float[] _mod = new float[8];
        private readonly Lfo[] _movers = [new(seed), new(seed + 1), new(seed + 2), new(seed + 3)];
        private readonly Hit[] _hits = new Hit[MaxHits];

        private const int MaxKeys = 8;
        private const float KeyAttackSeconds = 0.005f, KeyReleaseSeconds = 0.25f;
        private const int KeyRoot = 60;          // C4 plays the sample as recorded

        private struct KeyVoice
        {
            public bool Active, Held, Loop;
            public int Note;
            public double Pos;
            public float Env, Velocity;
            public PreviewClip Clip;
        }

        private readonly KeyVoice[] _keyVoices = new KeyVoice[MaxKeys];
        private int _lastVariant = -1;           // SCATTER (PICK FOLDER): the file the last hit played
        private readonly int[] _sounding = new int[LayerSnapshot.MaxChordNotes * 2];
        private int _soundingCount;
        private readonly int[] _pool = new int[LayerSnapshot.MaxSteps]; // WANDER: the ON steps, in order
        private int _walk;                       // WANDER: where along the pool the walk is
        private long _noteEndStep = -1;          // WANDER: the step the current note ends at
        private double _gateEnd;                 // SEQ: the step position the sounding note ends at
        private int _shownStep;                  // published step (SEQ: the step; WANDER: the pool step playing)
        private SynthMode _mode;
        private const int MaxLiveSounding = 16;
        private readonly int[] _liveNote = new int[MaxLiveSounding];
        private readonly double[] _liveEnd = new double[MaxLiveSounding];
        private int _liveCount;
        private double _livePrevBeat = -1;
        private Rng _rng = new(seed);
        private Svf _fl, _fr;
        private double _bedPos;
        private long _stepIndex = -1;
        private bool _gateOpen, _droning;
        private float _fade;
        private float _peak;
        private double _historyTimer;
        private double _tail;                    // seconds left to render a stopped synth
        private SynthEngine? _engine;            // the synth we last sent notes to
        private float _position;

        public void Start(LayerSnapshot? layer, ProjectSnapshot s)
        {
            _bedPos = 0;
            _stepIndex = -1;
            _noteEndStep = -1;
            _livePrevBeat = -1;
            _gateOpen = false;
            _fade = 0f; // fade in
            for (int m = 0; m < _movers.Length; m++) _movers[m].Reset();
            for (int h = 0; h < _hits.Length; h++) _hits[h].Active = false;
        }

        public void Stop(LayerSnapshot? layer)
        {
            if (_engine is { } e)
            {
                ReleaseSounding(e);
                ReleaseLive(e, double.MaxValue);
                e.SendRealtime(EngineCommand.AllNotesOff());
            }
            _droning = false;
            _tail = TailSeconds;
        }

        public void KeyOn(LayerSnapshot? layer, int note, float velocity)
        {
            if (layer is not { Type: LayerType.Sample, Sample: { } sample }) return;
            // A free voice, else steal the quietest.
            int slot = 0;
            for (int k = 0; k < _keyVoices.Length; k++)
            {
                if (!_keyVoices[k].Active) { slot = k; break; }
                if (_keyVoices[k].Env < _keyVoices[slot].Env) slot = k;
            }
            _keyVoices[slot] = new KeyVoice
            {
                Active = true, Held = true, Loop = layer.SampleMode == SampleMode.Bed, Note = note,
                Pos = 0, Env = 0f, Velocity = Math.Clamp(velocity, 0f, 1f), Clip = PickClip(layer, sample),
            };
        }

        public void KeyOff(int note)
        {
            for (int k = 0; k < _keyVoices.Length; k++)
                if (_keyVoices[k].Active && _keyVoices[k].Note == note) _keyVoices[k].Held = false;
        }

        private bool KeysActive()
        {
            foreach (ref readonly KeyVoice v in _keyVoices.AsSpan()) if (v.Active) return true;
            return false;
        }

        /// <summary>Adds the keyboard's voices: BED loops while held (with the bed's crossfade), SCATTER plays once.</summary>
        private bool RenderKeys(float pitch, int n, Span<float> l, Span<float> r)
        {
            bool any = false;
            float attack = 1f / (KeyAttackSeconds * rate), release = 1f / (KeyReleaseSeconds * rate);
            for (int k = 0; k < _keyVoices.Length; k++)
            {
                ref KeyVoice v = ref _keyVoices[k];
                if (!v.Active) continue;
                any = true;
                float[] vl = v.Clip.Left, vr = v.Clip.Right ?? v.Clip.Left;
                int length = vl.Length;
                if (length < 4) { v.Active = false; continue; }
                int xf = Math.Min(length / 4, v.Clip.SampleRate / 2);
                int loop = length - xf;
                double step = v.Clip.SampleRate / (double)rate * Math.Pow(2, (v.Note - KeyRoot + pitch) / 12.0);
                for (int i = 0; i < n; i++)
                {
                    if (v.Held) v.Env = MathF.Min(1f, v.Env + attack);
                    else
                    {
                        v.Env -= release;
                        if (v.Env <= 0f) { v.Active = false; break; }
                    }
                    double p = v.Pos;
                    float a, b;
                    if (v.Loop)
                    {
                        a = Read(vl, p);
                        b = Read(vr, p);
                        if (p < xf)
                        {
                            // As the bed: the head blends with the tail, so the wrap is seamless.
                            double t = p / xf * 0.25;
                            float fadeIn = SineTable.Sin(t), fadeOut = SineTable.Sin(t + 0.25);
                            a = a * fadeIn + Read(vl, p + loop) * fadeOut;
                            b = b * fadeIn + Read(vr, p + loop) * fadeOut;
                        }
                        v.Pos += step;
                        if (v.Pos >= loop) v.Pos -= loop;
                    }
                    else
                    {
                        if (p >= length - 1) { v.Active = false; break; }
                        a = Read(vl, p);
                        b = Read(vr, p);
                        v.Pos += step;
                    }
                    float g = v.Env * v.Velocity;
                    l[i] += a * g;
                    r[i] += b * g;
                }
            }
            return any;
        }

        /// <returns>Whether the layer produced sound in this block.</returns>
        public bool Render(LayerSnapshot layer, SynthEngine? synth, bool held, ProjectSnapshot s, bool playing, double beat, int index,
            Span<float> mixL, Span<float> mixR, Span<float> spL, Span<float> spR, Span<float> ecL, Span<float> ecR, LayerMonitor monitor)
        {
            int frames = mixL.Length;
            double beatsPerSample = s.Tempo / 60.0 / rate;

            // A different synth (patch changed): silence the old one.
            if (layer.Type != LayerType.Synth) synth = null;
            if (synth != _engine)
            {
                if (_engine is { } old)
                {
                    ReleaseSounding(old);
                    ReleaseLive(old, double.MaxValue);
                    old.SendRealtime(EngineCommand.AllNotesOff());
                }
                _engine = synth;
                _droning = false;
                _stepIndex = -1;
            }

            if (held && _engine is not null) _tail = TailSeconds; // live keys: keep rendering, plus the release afterwards
            if (layer.Type != LayerType.Sample) Array.Clear(_keyVoices); // keys played on a SAMPLE layer stop if it changes type
            bool keys = KeysActive();
            bool audible = playing || _fade > 0 || HitsActive() || keys || (_engine is not null && _tail > 0);
            if (!audible) return false;

            bool sounded = false;
            for (int start = 0; start < frames; start += Chunk)
            {
                int n = Math.Min(Chunk, frames - start);
                double chunkSeconds = n / (double)rate;
                double chunkBeat = beat + start * beatsPerSample;

                // Movers
                Array.Clear(_mod);
                for (int m = 0; m < LayerSnapshot.Movers; m++)
                {
                    MoverSnapshot mv = layer.Mover[m];
                    if (mv.Depth == 0) continue;
                    float v = _movers[m].Next(chunkSeconds / Math.Max(0.05f, mv.Period), Shape(mv.Shape), 0f);
                    _mod[(int)mv.Target] += v * mv.Depth;
                }

                float focus = Math.Clamp(layer.Focus + _mod[(int)MotionTarget.Focus], 0f, 1f);
                float distance = 1f - focus;
                float gain = layer.Mute ? 0f : layer.Level * MathF.Max(0f, 1f + _mod[(int)MotionTarget.Level])
                    * (MinFocusGain + (1f - MinFocusGain) * focus * focus);
                float pan = Math.Clamp(layer.Pan + _mod[(int)MotionTarget.Pan], -1f, 1f);
                float cutoff = layer.Cutoff * MathF.Pow(2f, _mod[(int)MotionTarget.Cutoff] * 4f - distance * FocusOctaves);
                float pitch = layer.Pitch + _mod[(int)MotionTarget.Pitch] * 12f;
                float space = Math.Clamp(layer.Space + _mod[(int)MotionTarget.Space] + distance * FocusSpace, 0f, 1f);
                float echo = Math.Clamp(layer.Echo + _mod[(int)MotionTarget.Echo], 0f, 1f);

                // Fade in at PLAY, out at STOP (sample layers; synths release by themselves)
                float fadeTarget = playing ? 1f : 0f, fadeStep = n / (FadeSeconds * rate);
                float fadeFrom = _fade;
                _fade = fadeTarget > _fade ? MathF.Min(1f, _fade + fadeStep) : MathF.Max(0f, _fade - fadeStep);

                Span<float> l = _l.AsSpan(0, n), r = _r.AsSpan(0, n);
                l.Clear();
                r.Clear();
                bool any = layer.Type switch
                {
                    LayerType.Sample when layer.Sample is { } sample => RenderSample(layer, sample, playing, pitch, n, chunkSeconds, l, r, fadeFrom) | (keys && RenderKeys(pitch, n, l, r)),
                    LayerType.Sample => keys && RenderKeys(pitch, n, l, r),
                    LayerType.Synth when _engine is { } engine => RenderSynth(layer, s, engine, playing, chunkBeat, pitch, n, chunkSeconds, l, r),
                    _ => false,
                };
                if (!any) { Decay(n); continue; }
                sounded = true;

                // Filter (skipped when wide open), then gain + pan into the master and sends.
                if (cutoff < 18000f)
                {
                    var c = new SvfCoefficients(cutoff, 0.1f, rate);
                    for (int i = 0; i < n; i++)
                    {
                        l[i] = _fl.Process(l[i], c, FilterType.LowPass12);
                        r[i] = _fr.Process(r[i], c, FilterType.LowPass12);
                    }
                }
                var (pl, pr) = Panning.Gains(pan);
                float gl = gain * pl, gr = gain * pr;
                for (int i = 0; i < n; i++)
                {
                    float a = l[i] * gl, b = r[i] * gr;
                    int o = start + i;
                    mixL[o] += a; mixR[o] += b;
                    spL[o] += a * space; spR[o] += b * space;
                    ecL[o] += a * echo; ecR[o] += b * echo;
                    _peak = MathF.Max(_peak, MathF.Max(MathF.Abs(a), MathF.Abs(b)));
                }
                Decay(n);
                monitor.Publish(index, _shownStep, _position, focus);
            }

            if (!playing) _tail -= frames / (double)rate;
            return sounded;

            void Decay(int n)
            {
                _historyTimer += n / (double)rate;
                if (_historyTimer < HistorySeconds) return;
                _historyTimer -= HistorySeconds;
                monitor.Push(index, _peak);
                _peak = 0f;
            }
        }

        private static LfoShape Shape(MotionShape shape) => shape switch
        {
            MotionShape.Triangle => LfoShape.Triangle,
            MotionShape.Drift => LfoShape.Drift,
            MotionShape.Random => LfoShape.SampleHold,
            _ => LfoShape.Sine,
        };

        private bool HitsActive()
        {
            foreach (ref readonly Hit h in _hits.AsSpan()) if (h.Active) return true;
            return false;
        }

        // ---- SAMPLE -------------------------------------------------------------------------

        private bool RenderSample(LayerSnapshot layer, PreviewClip sample, bool playing, float pitch, int n,
            double chunkSeconds, Span<float> l, Span<float> r, float fadeFrom)
        {
            float[] left = sample.Left, right = sample.Right ?? sample.Left;
            int length = left.Length;
            if (length < 4) return false;
            double rateRatio = sample.SampleRate / (double)rate;

            if (layer.SampleMode == SampleMode.Bed)
            {
                if (_fade <= 0f && fadeFrom <= 0f) return false;
                // Loop with a crossfade, so the wrap is seamless: loop length = length − xf, and the
                // first xf samples blend the file's own tail into its head.
                int xf = Math.Min(length / 4, sample.SampleRate / 2);
                int loop = length - xf;
                double step = rateRatio * Math.Pow(2, pitch / 12.0);
                for (int i = 0; i < n; i++)
                {
                    float g = fadeFrom + (_fade - fadeFrom) * i / n;
                    double p = _bedPos;
                    float a = Read(left, p), b = Read(right, p);
                    if (p < xf)
                    {
                        // Equal-power: beds are noise-like (uncorrelated), so this keeps the level steady.
                        double t = p / xf * 0.25;
                        float fadeIn = SineTable.Sin(t), fadeOut = SineTable.Sin(t + 0.25);
                        a = a * fadeIn + Read(left, p + loop) * fadeOut;
                        b = b * fadeIn + Read(right, p + loop) * fadeOut;
                    }
                    l[i] = a * g;
                    r[i] = b * g;
                    _bedPos += step;
                    if (_bedPos >= loop) _bedPos -= loop;
                }
                _position = (float)(_bedPos / length);
                return true;
            }

            // SCATTER: random one-shots, DENSITY per minute (pushed by its mover). Each hit plays its
            // own clip: the layer's file, or (PICK FOLDER) any file of its folder, never the same twice running.
            if (playing)
            {
                float density = layer.Density * MathF.Pow(2f, _mod[(int)MotionTarget.Density] * 2f);
                if (_rng.NextFloat() < density / 60.0 * chunkSeconds)
                {
                    for (int h = 0; h < _hits.Length; h++)
                    {
                        if (_hits[h].Active) continue;
                        PreviewClip clip = PickClip(layer, sample);
                        float semis = pitch + _rng.NextBipolar() * layer.PitchRandom * 12f;
                        var (gl, gr) = Panning.Gains(_rng.NextBipolar() * layer.PanRandom);
                        float level = 1f - _rng.NextFloat() * layer.LevelRandom;
                        _hits[h] = new Hit
                        {
                            Active = true, Pos = 0, Step = clip.SampleRate / (double)rate * Math.Pow(2, semis / 12.0),
                            GainL = gl * level, GainR = gr * level, Clip = clip,
                        };
                        break;
                    }
                }
            }

            bool any = false;
            for (int h = 0; h < _hits.Length; h++)
            {
                ref Hit hit = ref _hits[h];
                if (!hit.Active) continue;
                any = true;
                float[] hl = hit.Clip.Left, hr = hit.Clip.Right ?? hit.Clip.Left;
                int hitLength = hl.Length;
                for (int i = 0; i < n; i++)
                {
                    if (hit.Pos >= hitLength - 1)
                    {
                        hit.Active = false;
                        break;
                    }
                    l[i] += Read(hl, hit.Pos) * hit.GainL;
                    r[i] += Read(hr, hit.Pos) * hit.GainR;
                    hit.Pos += hit.Step;
                }
                _position = (float)(hit.Pos / hitLength);
            }
            return any;
        }

        private PreviewClip PickClip(LayerSnapshot layer, PreviewClip sample)
        {
            PreviewClip[] variants = layer.Variants;
            if (layer.Pick != ScatterPick.Folder || variants.Length == 0) return sample;
            if (variants.Length == 1) return variants[0];
            int i;
            if ((uint)_lastVariant >= (uint)variants.Length)
                i = Math.Min(variants.Length - 1, (int)(_rng.NextFloat() * variants.Length));
            else
            {
                // Any but the last one played: no file twice in a row.
                i = Math.Min(variants.Length - 2, (int)(_rng.NextFloat() * (variants.Length - 1)));
                if (i >= _lastVariant) i++;
            }
            _lastVariant = i;
            return variants[i];
        }

        private static float Read(float[] data, double pos)
        {
            int i = (int)pos;
            if ((uint)i >= (uint)(data.Length - 1)) return 0f;
            float f = (float)(pos - i);
            return data[i] + (data[i + 1] - data[i]) * f;
        }

        // ---- SYNTH --------------------------------------------------------------------------

        private bool RenderSynth(LayerSnapshot layer, ProjectSnapshot s, SynthEngine engine, bool playing, double beat,
            float pitch, int n, double chunkSeconds, Span<float> l, Span<float> r)
        {
            int transpose = (int)MathF.Round(pitch);
            if (layer.SynthMode != _mode)
            {
                // Switching modes: nothing of the old one keeps sounding.
                ReleaseSounding(engine);
                ReleaseLive(engine, double.MaxValue);
                _droning = false;
                _gateOpen = false;
                _stepIndex = -1;
                _noteEndStep = -1;
                _livePrevBeat = -1;
                _mode = layer.SynthMode;
            }
            if (playing)
            {
                switch (layer.SynthMode)
                {
                    case SynthMode.Drone:
                        if (!_droning)
                        {
                            ReleaseSounding(engine);
                            StartNotes(engine, 48 + s.Root + transpose, layer.Steps[0].Chord, 0.8f);
                            _droning = true;
                        }
                        break;
                    case SynthMode.Sequence: Sequence(layer, s, engine, beat, transpose); break;
                    case SynthMode.Wander: Wander(layer, s, engine, beat, transpose); break;
                    case SynthMode.Live: Live(layer, engine, beat, transpose); break;
                }
            }

            if (!playing && _tail <= 0) return false;
            Span<float> buffer = _synth.AsSpan(0, n * 2);
            engine.Render(buffer, 2);
            for (int i = 0; i < n; i++)
            {
                l[i] = buffer[i * 2];
                r[i] = buffer[i * 2 + 1];
            }
            return true;
        }

        /// <summary>
        /// SEQ: each step that plays (ON, and passing its PROB) releases what is sounding and
        /// starts its notes, which hold for the step's gate. A gate above one step ties over the
        /// following steps until it ends or the next note starts.
        /// </summary>
        private void Sequence(LayerSnapshot layer, ProjectSnapshot s, SynthEngine engine, double beat, int transpose)
        {
            int length = Math.Clamp(layer.Length, 1, LayerSnapshot.MaxSteps);
            double stepPos = beat / NoteDivisions.BeatsOf(layer.Division);
            long stepIndex = (long)Math.Floor(stepPos);
            if (stepIndex != _stepIndex)
            {
                _stepIndex = stepIndex;
                _shownStep = (int)(stepIndex % length);
                ref readonly StepSnapshot st = ref layer.Steps[_shownStep];
                if (st.On && _rng.NextFloat() < st.Probability)
                {
                    ReleaseSounding(engine);
                    StartNotes(engine, NoteOf(st, s) + transpose, st.Chord, st.Velocity);
                    _gateOpen = true;
                    float gate = st.Gate > 0 ? st.Gate : layer.Gate;
                    _gateEnd = stepIndex + Math.Clamp(gate, 0.01f, LayerSnapshot.MaxGate);
                }
            }
            if (_gateOpen && stepPos >= _gateEnd)
            {
                ReleaseSounding(engine);
                _gateOpen = false;
            }
            _position = (float)((stepPos % length) / length);
        }

        /// <summary>A step's note, or for RND steps a random note of the project's scale (around octave 3).</summary>
        private int NoteOf(in StepSnapshot st, ProjectSnapshot s) =>
            st.RandomNote ? Harmony.Degree(s.Root, s.Scale, (int)(_rng.NextFloat() * 8) - 1) - 12 : st.Note;

        /// <summary>
        /// WANDER: on each step, once the last note has held for HOLD steps, maybe (CHANCE) play the
        /// next note of a random walk along the ON steps (each step's note and chord); MOVE sets how
        /// far a move may jump, OCTAVE the chance of an octave up or down. With no steps on it
        /// wanders over the project's key instead.
        /// </summary>
        private void Wander(LayerSnapshot layer, ProjectSnapshot s, SynthEngine engine, double beat, int transpose)
        {
            double stepPos = beat / NoteDivisions.BeatsOf(layer.Division);
            long stepIndex = (long)Math.Floor(stepPos);
            _position = (float)(stepPos % 1.0);
            if (stepIndex == _stepIndex) return;
            _stepIndex = stepIndex;
            if (_noteEndStep >= 0 && stepIndex < _noteEndStep) return; // still holding
            ReleaseSounding(engine);
            _noteEndStep = -1;
            if (_rng.NextFloat() >= layer.WanderChance) return;        // a rest

            int length = Math.Clamp(layer.Length, 1, LayerSnapshot.MaxSteps), count = 0;
            for (int i = 0; i < length; i++) if (layer.Steps[i].On) _pool[count++] = i;
            int size = count > 0 ? count : 8;                           // no notes: the key, 8 degrees

            // The walk: a step of 1 up to MOVE x the pool, either way, bouncing off the ends.
            int reach = 1 + (int)MathF.Round(layer.WanderMove * (size - 1));
            int move = 1 + (int)(_rng.NextFloat() * reach);
            int next = _walk + (_rng.NextFloat() < 0.5f ? -move : move);
            if (size == 1) next = 0;
            else
            {
                int period = 2 * (size - 1);
                next = ((next % period) + period) % period;
                if (next >= size) next = period - next;
            }
            _walk = next;

            int note;
            ChordType chord = ChordType.None;
            float velocity = 0.8f;
            if (count > 0)
            {
                ref readonly StepSnapshot st = ref layer.Steps[_pool[_walk]];
                note = NoteOf(st, s);
                chord = st.Chord;
                velocity = st.Velocity;
                _shownStep = _pool[_walk];
            }
            else
            {
                note = Harmony.Degree(s.Root, s.Scale, _walk - 1) - 12;
                _shownStep = _walk;
            }
            if (_rng.NextFloat() < layer.WanderOctave) note += _rng.NextFloat() < 0.5f ? -12 : 12;
            velocity *= 0.85f + 0.15f * _rng.NextFloat(); // a little life
            StartNotes(engine, note + transpose, chord, velocity);
            _noteEndStep = stepIndex + Math.Max(1, layer.WanderHold);
        }

        /// <summary>LIVE: plays the recorded notes that start inside this chunk (the loop repeats every LiveBeats), and ends those due.</summary>
        private void Live(LayerSnapshot layer, SynthEngine engine, double beat, int transpose)
        {
            double loop = Math.Max(0.25, layer.LiveBeats);
            double from = _livePrevBeat < 0 || _livePrevBeat > beat ? beat - 1e-9 : _livePrevBeat;
            _livePrevBeat = beat;
            ReleaseLive(engine, beat);
            LiveNote[] notes = layer.LiveNotes;
            if (notes.Length > 0)
            {
                long firstLoop = (long)Math.Floor(from / loop), lastLoop = (long)Math.Floor(beat / loop);
                for (long k = firstLoop; k <= lastLoop; k++)
                    foreach (LiveNote note in notes)
                    {
                        double t = k * loop + note.Start;
                        if (t <= from || t > beat) continue;
                        StartLive(engine, Math.Clamp(note.Note + transpose, 0, 127), note.Velocity, t + note.Length);
                    }
            }
            _position = (float)(beat % loop / loop);
        }

        private void StartLive(SynthEngine engine, int note, float velocity, double endBeat)
        {
            if (_liveCount == MaxLiveSounding)
            {
                // Full: end the oldest to make room.
                engine.SendRealtime(EngineCommand.NoteOff(_liveNote[0]));
                Array.Copy(_liveNote, 1, _liveNote, 0, MaxLiveSounding - 1);
                Array.Copy(_liveEnd, 1, _liveEnd, 0, MaxLiveSounding - 1);
                _liveCount--;
            }
            engine.SendRealtime(EngineCommand.NoteOn(note, velocity));
            _liveNote[_liveCount] = note;
            _liveEnd[_liveCount++] = endBeat;
        }

        /// <summary>Ends LIVE notes due by <paramref name="beat"/> (everything with double.MaxValue).</summary>
        private void ReleaseLive(SynthEngine engine, double beat)
        {
            for (int i = 0; i < _liveCount;)
            {
                if (_liveEnd[i] > beat && beat != double.MaxValue) { i++; continue; }
                engine.SendRealtime(EngineCommand.NoteOff(_liveNote[i]));
                _liveCount--;
                _liveNote[i] = _liveNote[_liveCount];
                _liveEnd[i] = _liveEnd[_liveCount];
            }
        }

        private void StartNotes(SynthEngine engine, int root, ChordType chord, float velocity)
        {
            foreach (int offset in Harmony.ChordNotes(chord))
            {
                if (_soundingCount >= _sounding.Length) break;
                int note = Math.Clamp(root + offset, 0, 127);
                engine.SendRealtime(EngineCommand.NoteOn(note, velocity));
                _sounding[_soundingCount++] = note;
            }
        }

        private void ReleaseSounding(SynthEngine engine)
        {
            for (int i = 0; i < _soundingCount; i++) engine.SendRealtime(EngineCommand.NoteOff(_sounding[i]));
            _soundingCount = 0;
        }
    }
}
