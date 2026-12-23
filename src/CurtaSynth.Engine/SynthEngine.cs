using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp;
using CurtaSynth.Engine.Dsp.Fx;

namespace CurtaSynth.Engine;

/// <summary>
/// Top-level audio engine. <see cref="Render"/> runs on the audio thread and must stay
/// allocation- and lock-free (see docs/ARCHITECTURE.md, "Real-time rules").
///
/// Signal flow per voice:
///   OSC 1 (any model) + OSC 2 + OSC 3 (analog, sync/ring to OSC 1) + noise → mixer
///   → drive → filter → amp envelope × LEVEL mod → pan
/// Each note starts UNISON voices (detuned, spread across the stereo field), and at most
/// POLY notes sound at once.
/// then: voice mix → output level → effects (in FxChain order) → soft clip.
/// Modulation (LFOs, mod envelope, matrix) is evaluated every <see cref="ControlBlock"/>
/// samples; gain and pan are ramped across each control block.
/// </summary>
public sealed class SynthEngine : IEngineLink
{
    public const int MaxBlock = 4096;
    public const int VoiceCount = 16;
    public const int MaxUnison = 8;
    private const float MaxDriftCents = 18f;
    public const int ControlBlock = 32;

    private const float VoiceGain = 0.6f;

    private readonly ContentLibrary _content;
    private readonly SpscQueue<EngineCommand> _commands = new(1024);
    private readonly SpscQueue<EngineCommand> _realtime = new(1024); // second producer: the MIDI thread
    private readonly float[] _mixL = new float[MaxBlock], _mixR = new float[MaxBlock];
    private readonly float[] _voiceL = new float[ControlBlock], _voiceR = new float[ControlBlock];
    private readonly float[] _scopeBuffer = new float[MaxBlock];
    private readonly float[] _wtPosition = new float[MaxBlock];
    private readonly float[] _grPosition = new float[MaxBlock];
    private readonly float[] _monitorPositions = new float[GrainMonitor.MaxGrains];
    private readonly float[] _monitorAmplitudes = new float[GrainMonitor.MaxGrains];
    private readonly float[] _sources = new float[ModMatrix.SourceCount];
    private readonly float[] _dests = new float[ModMatrix.DestCount];
    private readonly float[] _globalLfoValues = new float[ModMatrix.LfoCount];
    private readonly Voice[] _voices = new Voice[VoiceCount];
    private Rng _rng = new(0xC0FFEE);
    private long _noteCounter;
    private float _peakL, _peakR;

    // Oscillator
    private OscModel _model = EngineDefaults.Model;
    private Waveform _waveform = EngineDefaults.Osc1Waveform;
    private float _osc1PitchCents = EngineDefaults.Osc1Pitch;
    private float _osc1Mix = EngineDefaults.Osc1Mix;
    private float _osc1PulseWidth = EngineDefaults.PulseWidth;
    private readonly Waveform[] _oscWave = [EngineDefaults.OtherOscWave, EngineDefaults.OtherOscWave]; // OSC 2, OSC 3
    private readonly float[] _oscPitchCents = new float[2];
    private readonly float[] _oscPulseWidth = [EngineDefaults.PulseWidth, EngineDefaults.PulseWidth];
    private readonly OscMod[] _oscMod = new OscMod[2];
    private readonly float[] _oscLevel = new float[2];
    private float _noiseLevel, _noiseColor = EngineDefaults.NoiseColor;
    private int _polyphony = EngineDefaults.Polyphony;
    private int _unison = EngineDefaults.Unison;
    private float _unisonDetune = EngineDefaults.UnisonDetune;
    private float _drift = EngineDefaults.Drift;

    // Playing: glide, legato, velocity, controllers
    private float _glide = EngineDefaults.Glide, _glideCoef = 1f;
    private bool _legato;
    private float _velocitySens = EngineDefaults.VelocitySens;
    private float _bendRange = EngineDefaults.BendRange;
    private float _bend, _bendSmoothed, _modWheel, _aftertouch;
    private bool _sustain;
    private int _lastNote = -1;

    // Sampler model
    private int _smpSource;
    private float _smpStart, _smpEnd = EngineDefaults.SmpEnd;
    private bool _smpLoop;

    private readonly PreviewPlayer _preview;
    private readonly PanelClicks _clicks;

    // Clock and tempo sync
    private float _tempo = EngineDefaults.Tempo, _swing;
    private double _beat; // beats since start, at TEMPO
    private readonly bool[] _lfoSync = new bool[ModMatrix.LfoCount];
    private readonly int[] _lfoDivision = [EngineDefaults.LfoDivision, EngineDefaults.LfoDivision, EngineDefaults.LfoDivision];
    private bool _delaySync;
    private int _delayDivision = EngineDefaults.DelayDivision;
    private float _delayFreeTime = EngineDefaults.DelayTime;

    // Arpeggiator: played keys feed it; it plays notes through the normal note path.
    private ArpMode _arpMode;
    private int _arpDivision = EngineDefaults.ArpDivision, _arpOctaves = 1;
    private float _arpGate = EngineDefaults.ArpGate;
    private bool _arpLatch;
    private readonly int[] _arpKeys = new int[16];
    private int _arpKeyCount, _arpKeysDown;
    private float _arpVelocity = 1f;
    private readonly int[] _arpSequence = new int[ArpMonitor.MaxSteps];
    private readonly int[] _arpSorted = new int[16];
    private int _arpLength, _arpStep = -1, _arpPlaying = -1;
    private long _arpStepCount;
    private double _arpUntilStep, _arpUntilGateOff;

    // Mono note stack (POLY 1): last-note priority, so releasing returns to the note still held.
    private readonly int[] _held = new int[32];
    private readonly float[] _heldVelocity = new float[32];
    private int _heldCount;
    private Smoother _level;
    private int _wtTable;
    private Smoother _wtPositionSmoother;
    private FmSettings _fm;
    private int _grSource;
    private Smoother _grPositionSmoother;
    private GrainSettings _grain;

    // Filter
    private FilterType _filterType = EngineDefaults.Filter;
    private float _cutoff = EngineDefaults.FilterCutoff, _cutoffSmoothed = EngineDefaults.FilterCutoff;
    private float _resonance = EngineDefaults.FilterResonance;
    private float _drive = EngineDefaults.FilterDrive;

    // Envelopes
    private EnvelopeSettings _ampEnv;
    private EnvelopeSettings _modEnv; // control rate

    // LFOs and matrix
    private readonly LfoShape[] _lfoShape = new LfoShape[ModMatrix.LfoCount];
    private readonly float[] _lfoRate = new float[ModMatrix.LfoCount];
    private readonly LfoMode[] _lfoMode = new LfoMode[ModMatrix.LfoCount];
    private readonly float[] _lfoPhase = new float[ModMatrix.LfoCount];
    private Lfo3 _globalLfos;
    private readonly ModSource[] _slotSource = new ModSource[ModMatrix.Slots];
    private readonly ModDest[] _slotDest = new ModDest[ModMatrix.Slots];
    private readonly float[] _slotAmount = new float[ModMatrix.Slots];

    // Placement and effects
    private float _pan = EngineDefaults.Pan, _spread = EngineDefaults.Spread;
    private readonly int[] _fxChain = FxChain.Decode(EngineDefaults.FxChain);
    private readonly Chorus _chorus;
    private readonly StereoDelay _delay;
    private readonly Reverb _reverb;
    private readonly Tremolo _tremolo;
    private readonly Drive _driveFx;
    private readonly Phaser _phaser;
    private readonly Flanger _flanger;
    private readonly Crush _crush;
    private readonly Eq _eq;
    private bool _tremoloSync;
    private int _tremoloDivision = EngineDefaults.TremoloDivision;
    private float _tremoloFreeRate = EngineDefaults.TremoloRate;
    private bool _phaserSync, _flangerSync;
    private int _phaserDivision = EngineDefaults.SweepDivision, _flangerDivision = EngineDefaults.SweepDivision;
    private float _phaserFreeRate = EngineDefaults.PhaserRate, _flangerFreeRate = EngineDefaults.FlangerRate;

    public SynthEngine(int sampleRate, ContentLibrary? content = null)
    {
        SampleRate = sampleRate;
        _content = content ?? ContentLibrary.BuiltIn;
        _level = new Smoother(EngineDefaults.Osc1Level, 10f, sampleRate);
        _preview = new PreviewPlayer(sampleRate);
        _clicks = new PanelClicks(sampleRate);
        _wtPositionSmoother = new Smoother(EngineDefaults.WtPosition, 30f, sampleRate);
        _grPositionSmoother = new Smoother(EngineDefaults.GrPosition, 30f, sampleRate);

        _fm.Algorithm = EngineDefaults.FmAlgorithm;
        _fm.Feedback = EngineDefaults.FmFeedback;
        for (int op = 0; op < FmAlgorithms.Operators; op++)
        {
            _fm.Ratio[op] = EngineDefaults.FmRatio[op];
            _fm.Level[op] = EngineDefaults.FmLevel[op];
            _fm.Decay[op] = EngineDefaults.FmDecay[op];
            _fm.Sustain[op] = EngineDefaults.FmSustain[op];
        }

        _grain = new GrainSettings
        {
            Size = EngineDefaults.GrSize,
            Density = EngineDefaults.GrDensity,
            Spray = EngineDefaults.GrSpray,
            Scan = EngineDefaults.GrScan,
            PitchRandom = EngineDefaults.GrPitchRandom,
            Shape = EngineDefaults.GrShape,
        };

        _ampEnv = new EnvelopeSettings
        {
            SampleRate = sampleRate,
            Attack = EngineDefaults.AmpAttack,
            Hold = EngineDefaults.AmpHold,
            Decay = EngineDefaults.AmpDecay,
            Sustain = EngineDefaults.AmpSustain,
            Release = EngineDefaults.AmpRelease,
            AttackCurve = EngineDefaults.AmpAttackCurve,
            DecayCurve = EngineDefaults.AmpDecayCurve,
            ReleaseCurve = EngineDefaults.AmpReleaseCurve,
        };
        _modEnv = new EnvelopeSettings
        {
            SampleRate = Math.Max(1, sampleRate / ControlBlock),
            Attack = EngineDefaults.ModEnvAttack,
            Decay = EngineDefaults.ModEnvDecay,
            Sustain = EngineDefaults.ModEnvSustain,
            Release = EngineDefaults.ModEnvRelease,
            AttackCurve = EngineDefaults.AmpAttackCurve,
            DecayCurve = EngineDefaults.AmpDecayCurve,
            ReleaseCurve = EngineDefaults.AmpReleaseCurve,
        };

        for (int l = 0; l < ModMatrix.LfoCount; l++)
        {
            _lfoShape[l] = EngineDefaults.LfoShapes[l];
            _lfoRate[l] = EngineDefaults.LfoRates[l];
            _lfoMode[l] = EngineDefaults.LfoMode;
            _globalLfos[l] = new Lfo((uint)(0xA5A5 + l * 31));
            _globalLfos[l].Reset();
        }
        for (int s = 0; s < ModMatrix.Slots; s++)
            (_slotSource[s], _slotDest[s]) = EngineDefaults.ModSlots[s];

        _chorus = new Chorus(sampleRate) { Rate = EngineDefaults.ChorusRate, Depth = EngineDefaults.ChorusDepth, Mix = EngineDefaults.ChorusMix };
        _delay = new StereoDelay(sampleRate)
        {
            Time = EngineDefaults.DelayTime, Feedback = EngineDefaults.DelayFeedback, Tone = EngineDefaults.DelayTone,
            Mode = EngineDefaults.Delay, Mix = EngineDefaults.DelayMix,
        };
        _reverb = new Reverb(sampleRate)
        {
            Decay = EngineDefaults.ReverbDecay, Size = EngineDefaults.ReverbSize, Damp = EngineDefaults.ReverbDamp,
            Predelay = EngineDefaults.ReverbPredelay, Mix = EngineDefaults.ReverbMix,
        };
        _tremolo = new Tremolo(sampleRate) { Rate = EngineDefaults.TremoloRate, Width = EngineDefaults.TremoloWidth };
        _driveFx = new Drive(sampleRate) { Gain = EngineDefaults.DriveGain, Tone = EngineDefaults.DriveTone };
        _phaser = new Phaser(sampleRate)
        {
            Rate = EngineDefaults.PhaserRate, Depth = EngineDefaults.PhaserDepth, Feedback = EngineDefaults.PhaserFeedback,
            Stages = EngineDefaults.PhaserStages,
        };
        _flanger = new Flanger(sampleRate)
        {
            Rate = EngineDefaults.FlangerRate, Depth = EngineDefaults.FlangerDepth, Feedback = EngineDefaults.FlangerFeedback,
            Delay = EngineDefaults.FlangerDelay,
        };
        _crush = new Crush(sampleRate) { Bits = EngineDefaults.CrushBits, Rate = EngineDefaults.CrushRate, Noise = EngineDefaults.CrushNoise };
        _eq = new Eq(sampleRate) { MidFreq = EngineDefaults.EqMidFreq };

        for (int i = 0; i < _voices.Length; i++)
        {
            ref Voice v = ref _voices[i];
            v.Grains = new GrainCloud((uint)(0x1234567 + i * 7919));
            v.NoiseRng = new Rng((uint)(0xD00D + i * 131));
            v.UnisonGain = 1f;
            v.DriftRate = 0.25f + 0.4f * (i * 0.618f % 1f); // 0.25–0.65 Hz, spread so voices don't wander in step
            for (int l = 0; l < ModMatrix.LfoCount; l++)
            {
                v.Lfos[l] = new Lfo((uint)(0xBEEF + i * 97 + l * 13));
                v.Drift[l] = new Lfo((uint)(0xF00D + i * 53 + l * 17));
                v.Drift[l].Reset();
            }
        }
    }

    public int SampleRate { get; }
    public SampleRing Scope { get; } = new(16384);
    public EnvelopeMonitor AmpEnvelope { get; } = new();
    public EnvelopeMonitor ModEnvelope { get; } = new();
    public GrainMonitor Grains { get; } = new();
    public LfoMonitor Lfos { get; } = new();
    public LevelMonitor Output { get; } = new();
    public ArpMonitor Arp { get; } = new();
    public PlaybackMonitor PreviewPlayback { get; } = new();
    public PlaybackMonitor SamplerPlayback { get; } = new();

    public void Preview(PreviewClip? clip) => _preview.Request(clip);

    public void Click(PanelSound sound) => _clicks.Request(sound);

    /// <summary>Other audio summed into the output after the effects (the CREATE project player). Set before audio starts.</summary>
    public IAudioMixIn? MixIn { get; set; }

    public bool Send(in EngineCommand command) => _commands.TryEnqueue(command);

    public bool SendRealtime(in EngineCommand command) => _realtime.TryEnqueue(command);

    /// <summary>Number of voices currently sounding (gate on or releasing). For tests and meters.</summary>
    public int ActiveVoices
    {
        get
        {
            int n = 0;
            foreach (ref readonly Voice v in _voices.AsSpan()) if (v.Amp.IsActive) n++;
            return n;
        }
    }

    /// <summary>
    /// Fill an interleaved float buffer. Audio thread only. Stereo engine: with 2+ channels,
    /// channel 0 is left and channel 1 right (extra channels get silence); with 1 channel, the mono sum.
    /// </summary>
    public void Render(Span<float> interleaved, int channels)
    {
        DrainCommands();

        int totalFrames = interleaved.Length / channels;
        int offset = 0;
        while (offset < totalFrames)
        {
            int frames = Math.Min(MaxBlock, totalFrames - offset);
            Span<float> left = _mixL.AsSpan(0, frames), right = _mixR.AsSpan(0, frames);
            RenderStereo(left, right);
            PublishTelemetry();

            Span<float> dest = interleaved.Slice(offset * channels, frames * channels);
            for (int i = 0, j = 0; i < frames; i++)
            {
                if (channels == 1)
                {
                    dest[j++] = 0.5f * (left[i] + right[i]);
                    continue;
                }
                dest[j++] = left[i];
                dest[j++] = right[i];
                for (int c = 2; c < channels; c++) dest[j++] = 0f;
            }
            offset += frames;
        }
    }

    private void RenderStereo(Span<float> left, Span<float> right)
    {
        left.Clear();
        right.Clear();
        int frames = left.Length;

        // Smoothed per-sample controls, shared by all voices.
        for (int i = 0; i < frames; i++)
        {
            _wtPosition[i] = _wtPositionSmoother.Next();
            _grPosition[i] = _grPositionSmoother.Next();
        }

        if (_delaySync) _delay.Time = NoteDivisions.Seconds(_delayDivision, _tempo);
        if (_tremoloSync) _tremolo.Rate = 1f / NoteDivisions.Seconds(_tremoloDivision, _tempo);
        if (_phaserSync) _phaser.Rate = 1f / NoteDivisions.Seconds(_phaserDivision, _tempo);
        if (_flangerSync) _flanger.Rate = 1f / NoteDivisions.Seconds(_flangerDivision, _tempo);

        for (int start = 0; start < frames; start += ControlBlock)
        {
            int n = Math.Min(ControlBlock, frames - start);
            ArpTick(n);
            AdvanceGlobalLfos(n);
            _beat += n * _tempo / 60.0 / SampleRate;
            _cutoffSmoothed += (_cutoff - _cutoffSmoothed) * 0.15f;
            _bendSmoothed += (_bend - _bendSmoothed) * 0.3f;
            // Glide: exponential approach, ~95% of the way in GLIDE seconds.
            _glideCoef = _glide > 0 ? 1f - MathF.Exp(-3f * n / (_glide * SampleRate)) : 1f;

            for (int v = 0; v < _voices.Length; v++)
            {
                if (_voices[v].Amp.IsActive)
                    RenderVoice(ref _voices[v], start, n, left.Slice(start, n), right.Slice(start, n));
            }
        }

        // Output level, scope tap (pre-effects), effects, soft clip, meters.
        Span<float> scope = _scopeBuffer.AsSpan(0, frames);
        for (int i = 0; i < frames; i++)
        {
            float g = VoiceGain * _level.Next();
            left[i] *= g;
            right[i] *= g;
            scope[i] = 0.5f * (left[i] + right[i]);
        }
        Scope.Write(scope);

        foreach (int fx in _fxChain)
        {
            switch (fx)
            {
                case FxChain.Chorus when _chorus.Mix > 0: _chorus.Process(left, right); break;
                case FxChain.Delay when _delay.Mix > 0: _delay.Process(left, right); break;
                case FxChain.Reverb when _reverb.Mix > 0: _reverb.Process(left, right); break;
                case FxChain.Tremolo when _tremolo.Mix > 0: _tremolo.Process(left, right); break;
                case FxChain.Drive when _driveFx.Mix > 0: _driveFx.Process(left, right); break;
                case FxChain.Phaser when _phaser.Mix > 0: _phaser.Process(left, right); break;
                case FxChain.Flanger when _flanger.Mix > 0: _flanger.Process(left, right); break;
                case FxChain.Crush when _crush.Mix > 0: _crush.Process(left, right); break;
                case FxChain.Eq when _eq.Mix > 0: _eq.Process(left, right); break;
            }
        }

        MixIn?.MixInto(left, right);                // the project (its own buses), alongside the live synth
        _preview.Mix(left, right, PreviewPlayback); // after the effects: auditioning never colours the patch
        _clicks.Mix(left, right);                   // knob and button sounds, at their own fixed level

        float decay = MathF.Exp(-frames / (0.3f * SampleRate));
        _peakL *= decay;
        _peakR *= decay;
        for (int i = 0; i < frames; i++)
        {
            left[i] = MathF.Tanh(left[i]);
            right[i] = MathF.Tanh(right[i]);
            _peakL = MathF.Max(_peakL, MathF.Abs(left[i]));
            _peakR = MathF.Max(_peakR, MathF.Abs(right[i]));
        }
    }

    /// <summary>Free-running LFOs. Tempo-synced ones are phase-locked to the beat clock.</summary>
    private void AdvanceGlobalLfos(int samples)
    {
        for (int l = 0; l < ModMatrix.LfoCount; l++)
            _globalLfoValues[l] = _lfoSync[l]
                ? _globalLfos[l].SyncTo(_beat / NoteDivisions.BeatsOf(_lfoDivision[l]), _lfoShape[l], _lfoPhase[l])
                : _globalLfos[l].Next(_lfoRate[l] * samples / (double)SampleRate, _lfoShape[l], _lfoPhase[l]);
    }

    /// <summary>LFO speed in Hz: the RATE knob, or the synced note length at the current tempo.</summary>
    private double LfoHz(int l) => _lfoSync[l] ? _tempo / 60.0 / NoteDivisions.BeatsOf(_lfoDivision[l]) : _lfoRate[l];

    private void RenderVoice(ref Voice voice, int start, int n, Span<float> outL, Span<float> outR)
    {
        // ---- modulation -------------------------------------------------------------------
        for (int l = 0; l < ModMatrix.LfoCount; l++)
        {
            float own = voice.Lfos[l].Next(LfoHz(l) * n / SampleRate, _lfoShape[l], _lfoPhase[l]);
            _sources[(int)ModSource.Lfo1 + l] = _lfoMode[l] == LfoMode.Free ? _globalLfoValues[l] : own;
        }
        voice.ModEnv.Prepare(_modEnv);
        _sources[(int)ModSource.ModEnv] = voice.ModEnv.Next(_modEnv);
        _sources[(int)ModSource.AmpEnv] = voice.Amp.Value;
        _sources[(int)ModSource.Velocity] = voice.Velocity;
        _sources[(int)ModSource.Note] = (voice.Note - 60) / 60f;
        _sources[(int)ModSource.Random] = voice.Random;
        _sources[(int)ModSource.ModWheel] = _modWheel;
        _sources[(int)ModSource.Aftertouch] = _aftertouch;
        _sources[(int)ModSource.PitchBend] = _bendSmoothed;

        Array.Clear(_dests);
        for (int s = 0; s < ModMatrix.Slots; s++)
            if (_slotSource[s] != ModSource.None && _slotDest[s] != ModDest.None)
                _dests[(int)_slotDest[s]] += _sources[(int)_slotSource[s]] * _slotAmount[s];

        // ---- pitch: note + oscillator tuning + PITCH mod + unison detune + drift -------------
        Span<float> bufL = _voiceL.AsSpan(0, n), bufR = _voiceR.AsSpan(0, n);
        float drift1 = 0, drift2 = 0, drift3 = 0;
        if (_drift > 0)
        {
            double cycles = voice.DriftRate * n / (double)SampleRate;
            float depth = _drift * MaxDriftCents / 100f;
            drift1 = voice.Drift[0].Next(cycles, LfoShape.Drift, 0) * depth;
            drift2 = voice.Drift[1].Next(cycles * 1.13, LfoShape.Drift, 0) * depth;
            drift3 = voice.Drift[2].Next(cycles * 0.87, LfoShape.Drift, 0) * depth;
        }
        voice.GlideNote += (voice.Note - voice.GlideNote) * _glideCoef;
        float baseNote = voice.GlideNote + voice.UnisonCents / 100f + _dests[(int)ModDest.Pitch] * 24f + _bendSmoothed * _bendRange;
        float note = baseNote + _osc1PitchCents / 100f + drift1;
        double inc = Math.Clamp(Tuning.NoteToHz(note) / SampleRate, 1e-6, 0.49);
        float pwMod = _dests[(int)ModDest.PulseWidth] * 0.45f;
        bool stereoSource = false;
        float pan = _pan + _dests[(int)ModDest.Pan];

        switch (_model)
        {
            case OscModel.Analog:
                float pw1 = Math.Clamp(_osc1PulseWidth + pwMod, 0.05f, 0.95f);
                for (int i = 0; i < n; i++) bufL[i] = voice.Analog.Next(_waveform, inc, pw1);
                break;
            case OscModel.Wavetable:
                WavetableOscillator.Render(ref voice.WavetablePhase, _content.Wavetables[_wtTable],
                    _wtPosition.AsSpan(start, n), _dests[(int)ModDest.WtPosition], inc, bufL);
                break;
            case OscModel.Fm:
            {
                FmSettings fm = _fm;
                float amount = Math.Clamp(1f + _dests[(int)ModDest.FmAmount], 0f, 2f);
                for (int op = 0; op < FmAlgorithms.Operators; op++)
                    if (!FmAlgorithms.IsCarrier(fm.Algorithm, op)) fm.Level[op] = Math.Clamp(fm.Level[op] * amount, 0f, 1f);
                fm.Feedback = Math.Clamp(fm.Feedback + _dests[(int)ModDest.FmFeedback], 0f, 1f);
                voice.Fm.Render(fm, inc, SampleRate, bufL);
                break;
            }
            case OscModel.Sampler:
                RenderSampler(ref voice, note, bufL, bufR);
                stereoSource = true;
                break;
            case OscModel.Granular:
            {
                GrainSettings gs = _grain;
                gs.Size *= MathF.Pow(2f, 3f * _dests[(int)ModDest.GrSize]);
                gs.Density *= MathF.Pow(2f, 3f * _dests[(int)ModDest.GrDensity]);
                gs.Spray = Math.Clamp(gs.Spray + _dests[(int)ModDest.GrSpray], 0f, 1f);
                SampleSource? grains = _content.Samples.Get(_grSource);
                double ratio = Math.Pow(2, (note - (grains?.Root ?? SampleSource.DefaultRootNote)) / 12.0); // tuned sources ("GLASS PAD A3") play in tune
                voice.Grains.Render(gs, grains, ratio, _grPosition.AsSpan(start, n),
                    _dests[(int)ModDest.GrPosition], pan, _spread, SampleRate, bufL, bufR);
                stereoSource = true; // grains are already placed in the stereo field
                break;
            }
        }

        // ---- mixer: OSC 1 level + OSC 2 + OSC 3 + noise --------------------------------------
        MixOscillators(ref voice, bufL, bufR, stereoSource, inc, baseNote, drift2, drift3, pwMod);

        // ---- filter (with optional drive) ---------------------------------------------------
        float cutoff = _cutoffSmoothed * MathF.Pow(2f, _dests[(int)ModDest.Cutoff] * 5f);
        var coeffs = new SvfCoefficients(cutoff, Math.Clamp(_resonance + _dests[(int)ModDest.Resonance], 0f, 1f), SampleRate);
        bool bypass = _filterType == FilterType.LowPass12 && cutoff >= 19000f && _resonance <= 0f;
        float driveGain = 1f + 7f * _drive, driveNorm = _drive > 0 ? 1f / MathF.Tanh(driveGain) : 1f;
        if (!bypass || _drive > 0)
        {
            for (int i = 0; i < n; i++)
            {
                float x = _drive > 0 ? MathF.Tanh(bufL[i] * driveGain) * driveNorm : bufL[i];
                bufL[i] = bypass ? x : voice.Filter.ProcessLeft(x, coeffs, _filterType);
                if (!stereoSource) continue;
                float y = _drive > 0 ? MathF.Tanh(bufR[i] * driveGain) * driveNorm : bufR[i];
                bufR[i] = bypass ? y : voice.Filter.ProcessRight(y, coeffs, _filterType);
            }
        }

        // ---- amp, level mod, pan: ramped across the control block -------------------------
        float gain = Math.Clamp(1f + _dests[(int)ModDest.Level], 0f, 2f) * voice.UnisonGain * voice.VelocityGain;
        // Granular places each grain itself; everything else is panned here (a balance, for the stereo sampler).
        var (panL, panR) = _model == OscModel.Granular ? (1f, 1f) : Panning.Gains(pan + _spread * voice.SpreadPan);
        float g0 = voice.LastGain, l0 = voice.LastPanL, r0 = voice.LastPanR, step = 1f / n;

        voice.Amp.Prepare(_ampEnv);
        for (int i = 0; i < n; i++)
        {
            float t = (i + 1) * step;
            float env = voice.Amp.Next(_ampEnv) * (g0 + (gain - g0) * t);
            float gl = l0 + (panL - l0) * t, gr = r0 + (panR - r0) * t;
            if (stereoSource)
            {
                outL[i] += bufL[i] * env * gl;
                outR[i] += bufR[i] * env * gr;
            }
            else
            {
                outL[i] += bufL[i] * env * gl;
                outR[i] += bufL[i] * env * gr;
            }
            if (!voice.Amp.IsActive) break;
        }
        voice.LastGain = gain;
        voice.LastPanL = panL;
        voice.LastPanR = panR;
    }

    /// <summary>
    /// Scales OSC 1 (already in the buffers) by its mix level and adds OSC 2, OSC 3 and noise.
    /// OSC 2/3 can hard-sync to OSC 1's cycle (tracked as a master phase whatever OSC 1's
    /// model is) or ring-modulate with OSC 1's output.
    /// </summary>
    private void MixOscillators(ref Voice voice, Span<float> bufL, Span<float> bufR, bool stereo,
        double masterInc, float baseNote, float drift2, float drift3, float pwMod)
    {
        bool osc2 = _oscLevel[0] > 0, osc3 = _oscLevel[1] > 0, noise = _noiseLevel > 0;
        float osc1Gain = _osc1Mix;
        if (!osc2 && !osc3 && !noise)
        {
            if (osc1Gain == 1f) return;
            for (int i = 0; i < bufL.Length; i++) { bufL[i] *= osc1Gain; bufR[i] *= osc1Gain; }
            return;
        }

        double inc2 = Math.Clamp(Tuning.NoteToHz(baseNote + _oscPitchCents[0] / 100f + _dests[(int)ModDest.Osc2Pitch] * 24f + drift2) / SampleRate, 1e-6, 0.49);
        double inc3 = Math.Clamp(Tuning.NoteToHz(baseNote + _oscPitchCents[1] / 100f + _dests[(int)ModDest.Osc3Pitch] * 24f + drift3) / SampleRate, 1e-6, 0.49);
        float pw2 = Math.Clamp(_oscPulseWidth[0] + pwMod, 0.05f, 0.95f), pw3 = Math.Clamp(_oscPulseWidth[1] + pwMod, 0.05f, 0.95f);
        // Noise colour: a one-pole low-pass swept exponentially from wide open (white) down to
        // ~150 Hz (dark). Make-up gain keeps the RMS level the same whatever the colour.
        float darkest = 2f * MathF.PI * 150f / SampleRate;
        float noiseCoeff = MathF.Pow(darkest, _noiseColor);
        float noiseGain = _noiseLevel / MathF.Sqrt(noiseCoeff / (2f - noiseCoeff)) * 0.6f;
        bool sync = _oscMod[0] == OscMod.Sync || _oscMod[1] == OscMod.Sync;

        for (int i = 0; i < bufL.Length; i++)
        {
            float o1 = stereo ? 0.5f * (bufL[i] + bufR[i]) : bufL[i];
            bool wrapped = false;
            if (sync)
            {
                voice.MasterPhase += masterInc;
                if (voice.MasterPhase >= 1) { voice.MasterPhase -= 1; wrapped = true; }
            }

            float extra = 0;
            if (osc2)
            {
                if (wrapped && _oscMod[0] == OscMod.Sync) voice.Osc2.Reset(voice.MasterPhase * inc2 / masterInc);
                float y = voice.Osc2.Next(_oscWave[0], inc2, pw2);
                extra += (_oscMod[0] == OscMod.Ring ? y * o1 : y) * _oscLevel[0];
            }
            if (osc3)
            {
                if (wrapped && _oscMod[1] == OscMod.Sync) voice.Osc3.Reset(voice.MasterPhase * inc3 / masterInc);
                float y = voice.Osc3.Next(_oscWave[1], inc3, pw3);
                extra += (_oscMod[1] == OscMod.Ring ? y * o1 : y) * _oscLevel[1];
            }
            if (noise)
            {
                voice.NoiseState += (voice.NoiseRng.NextBipolar() - voice.NoiseState) * noiseCoeff;
                extra += voice.NoiseState * noiseGain;
            }

            bufL[i] = bufL[i] * osc1Gain + extra;
            if (stereo) bufR[i] = bufR[i] * osc1Gain + extra;
        }
    }

    /// <summary>
    /// Sampler: reads the source from START towards END (backwards if END is before START),
    /// pitched relative to the sample's root note, looping the region if LOOP is on; once a
    /// one-shot reaches the end it's silent until the next note.
    /// </summary>
    private void RenderSampler(ref Voice voice, float note, Span<float> outL, Span<float> outR)
    {
        // Each note picks the recording nearest its pitch from the source's multisample set.
        if (double.IsNaN(voice.SamplePos)) voice.SampleIndex = _content.Samples.Nearest(_smpSource, note);
        SampleSource? src = _content.Samples.Get(voice.SampleIndex);
        if (src is null || src.Data.Length < 2)
        {
            outL.Clear();
            outR.Clear();
            return;
        }

        float[] l = src.Left ?? src.Data, r = src.Right ?? src.Data;
        int last = src.Data.Length - 2;
        double a = _smpStart * last, b = _smpEnd * last;
        bool reverse = b < a;
        double lo = Math.Min(a, b), hi = Math.Max(a, b), span = Math.Max(1, hi - lo);
        double step = Math.Pow(2, (note - src.Root) / 12.0) * src.SampleRate / SampleRate * (reverse ? -1 : 1);
        if (double.IsNaN(voice.SamplePos)) voice.SamplePos = reverse ? hi : lo;

        for (int i = 0; i < outL.Length; i++)
        {
            double pos = voice.SamplePos;
            if (pos < lo || pos > hi)
            {
                if (!_smpLoop)
                {
                    outL[i..].Clear();
                    outR[i..].Clear();
                    return;
                }
                pos = reverse ? hi - ((lo - pos) % span) : lo + ((pos - hi) % span);
            }
            int idx = Math.Clamp((int)pos, 0, last);
            float frac = (float)(pos - idx);
            outL[i] = l[idx] + (l[idx + 1] - l[idx]) * frac;
            outR[i] = r[idx] + (r[idx + 1] - r[idx]) * frac;
            voice.SamplePos = pos + step;
        }
    }

    private void DrainCommands()
    {
        while (_commands.TryDequeue(out EngineCommand cmd)) Execute(cmd);
        while (_realtime.TryDequeue(out EngineCommand cmd)) Execute(cmd);
    }

    private void Execute(in EngineCommand cmd)
    {
        switch (cmd.Type)
        {
            case EngineCommandType.NoteOn:
                if (_arpMode != ArpMode.Off) ArpKeyDown(cmd.Note, cmd.Value);
                else NoteOn(cmd.Note, cmd.Value);
                break;
            case EngineCommandType.NoteOff:
                if (_arpMode != ArpMode.Off) ArpKeyUp(cmd.Note);
                else NoteOff(cmd.Note);
                break;
            case EngineCommandType.AllNotesOff:
                ArpStop(clearKeys: true);
                _heldCount = 0;
                foreach (ref Voice v in _voices.AsSpan()) Release(ref v);
                break;
            case EngineCommandType.SetParam: SetParam(cmd.Param, cmd.Value); break;
            case EngineCommandType.PitchBend: _bend = Math.Clamp(cmd.Value, -1f, 1f); break;
            case EngineCommandType.ModWheel: _modWheel = Math.Clamp(cmd.Value, 0f, 1f); break;
            case EngineCommandType.Aftertouch: _aftertouch = Math.Clamp(cmd.Value, 0f, 1f); break;
            case EngineCommandType.Sustain:
                _sustain = cmd.Value >= 0.5f;
                if (!_sustain)
                    foreach (ref Voice v in _voices.AsSpan())
                        if (v.Sustained) Release(ref v);
                break;
        }
    }

    // ---- arpeggiator ---------------------------------------------------------------------

    private void ArpKeyDown(int note, float velocity)
    {
        if (_arpLatch && _arpKeysDown == 0) _arpKeyCount = 0; // latched chord: a fresh press starts a new one
        bool wasIdle = _arpKeyCount == 0;
        if (Array.IndexOf(_arpKeys, note, 0, _arpKeyCount) < 0 && _arpKeyCount < _arpKeys.Length)
            _arpKeys[_arpKeyCount++] = note;
        _arpKeysDown++;
        _arpVelocity = velocity;
        if (wasIdle)
        {
            _arpUntilStep = 0; // first step right away
            _arpStep = -1;
            _arpStepCount = 0;
        }
    }

    private void ArpKeyUp(int note)
    {
        _arpKeysDown = Math.Max(0, _arpKeysDown - 1);
        if (_arpLatch) return; // latched: keep playing what was held
        int i = Array.IndexOf(_arpKeys, note, 0, _arpKeyCount);
        if (i < 0) return;
        Array.Copy(_arpKeys, i + 1, _arpKeys, i, _arpKeyCount - i - 1);
        _arpKeyCount--;
        if (_arpKeyCount == 0) ArpStop(clearKeys: false);
    }

    private void ArpStop(bool clearKeys)
    {
        if (_arpPlaying >= 0) NoteOff(_arpPlaying);
        _arpPlaying = -1;
        _arpStep = -1;
        if (clearKeys)
        {
            _arpKeyCount = 0;
            _arpKeysDown = 0;
        }
        Arp.Publish([], -1, _arpStepCount);
    }

    /// <summary>Advances the arpeggiator by one control block: gate-off, then the next step when it's due.</summary>
    private void ArpTick(int samples)
    {
        if (_arpMode == ArpMode.Off || _arpKeyCount == 0) return;

        if (_arpPlaying >= 0 && (_arpUntilGateOff -= samples) <= 0)
        {
            NoteOff(_arpPlaying);
            _arpPlaying = -1;
        }
        if ((_arpUntilStep -= samples) > 0) return;

        BuildArpSequence();
        _arpStep = _arpMode == ArpMode.Random ? (int)(_rng.NextFloat() * _arpLength) : (_arpStep + 1) % _arpLength;
        int note = _arpSequence[_arpStep];
        if (_arpPlaying >= 0) NoteOff(_arpPlaying);
        NoteOn(note, _arpVelocity);
        _arpPlaying = note;

        // Swing: even steps longer, odd steps shorter, by the same amount.
        double step = NoteDivisions.Seconds(_arpDivision, _tempo) * SampleRate;
        double length = step * (_arpStepCount % 2 == 0 ? 1 + _swing : 1 - _swing);
        _arpUntilGateOff = length * _arpGate;
        _arpUntilStep += length;
        _arpStepCount++;
        Arp.Publish(_arpSequence.AsSpan(0, _arpLength), _arpStep, _arpStepCount);
    }

    /// <summary>Held keys → the note pattern for the current mode, repeated over ARP OCTAVES.</summary>
    private void BuildArpSequence()
    {
        int keys = _arpKeyCount;
        _arpKeys.AsSpan(0, keys).CopyTo(_arpSorted);
        if (_arpMode != ArpMode.Played) _arpSorted.AsSpan(0, keys).Sort();

        int n = 0;
        for (int o = 0; o < _arpOctaves; o++)
            for (int k = 0; k < keys && n < _arpSequence.Length; k++)
                _arpSequence[n++] = Math.Min(127, _arpSorted[k] + 12 * o);

        switch (_arpMode)
        {
            case ArpMode.Down:
                _arpSequence.AsSpan(0, n).Reverse();
                break;
            case ArpMode.UpDown when n > 2:
                // Up then back down, without repeating the top and bottom notes.
                for (int i = n - 2; i > 0 && n < _arpSequence.Length; i--) _arpSequence[n++] = _arpSequence[i];
                break;
        }
        _arpLength = n;
    }

    private bool IsMono => _polyphony == 1;

    private bool AnyGateOn()
    {
        foreach (ref readonly Voice v in _voices.AsSpan()) if (v.Amp.IsGateOn) return true;
        return false;
    }

    /// <summary>
    /// Glide: from the previous note's pitch. With LEGATO on, only when this note overlaps one
    /// still held (the classic "glide when playing legato").
    /// </summary>
    private void NoteOn(int note, float velocity)
    {
        bool overlapping = AnyGateOn();
        if (IsMono) PushHeld(note, velocity);

        if (IsMono && _legato && overlapping)
        {
            MoveTo(note); // same envelopes, new pitch
        }
        else
        {
            bool glide = _glide > 0 && _lastNote >= 0 && (!_legato || overlapping);
            StartNote(note, velocity, glide ? _lastNote : null);
        }
        _lastNote = note;
    }

    /// <summary>In mono, releasing the sounding note falls back to the most recent note still held.</summary>
    private void NoteOff(int note)
    {
        if (IsMono)
        {
            RemoveHeld(note);
            if (!IsSounding(note)) return; // a note underneath the stack: nothing to change
            if (_heldCount > 0)
            {
                int previous = _held[_heldCount - 1];
                if (_legato) MoveTo(previous);
                else StartNote(previous, _heldVelocity[_heldCount - 1], _glide > 0 ? note : null);
                _lastNote = previous;
                return;
            }
        }

        foreach (ref Voice v in _voices.AsSpan())
        {
            if (v.Note != note || !v.Amp.IsGateOn) continue;
            if (_sustain) v.Sustained = true; // the pedal holds it
            else Release(ref v);
        }
    }

    private bool IsSounding(int note)
    {
        foreach (ref readonly Voice v in _voices.AsSpan()) if (v.Note == note && v.Amp.IsGateOn) return true;
        return false;
    }

    /// <summary>Legato: retarget every held voice to a new note without restarting envelopes (it glides if GLIDE is set).</summary>
    private void MoveTo(int note)
    {
        foreach (ref Voice v in _voices.AsSpan())
            if (v.Amp.IsGateOn) v.Note = note;
    }

    private void Release(ref Voice v)
    {
        v.Sustained = false;
        v.Amp.NoteOff(_ampEnv);
        v.ModEnv.NoteOff(_modEnv);
    }

    private void PushHeld(int note, float velocity)
    {
        RemoveHeld(note);
        if (_heldCount == _held.Length) RemoveAt(0); // forget the oldest
        _held[_heldCount] = note;
        _heldVelocity[_heldCount] = velocity;
        _heldCount++;
    }

    private void RemoveHeld(int note)
    {
        for (int i = _heldCount - 1; i >= 0; i--)
            if (_held[i] == note) RemoveAt(i);
    }

    private void RemoveAt(int index)
    {
        for (int i = index; i < _heldCount - 1; i++)
        {
            _held[i] = _held[i + 1];
            _heldVelocity[i] = _heldVelocity[i + 1];
        }
        _heldCount--;
    }

    private void SetParam(ParamId param, float value)
    {
        switch (param)
        {
            case ParamId.OscModel: _model = (OscModel)Math.Clamp((int)value, 0, (int)OscModel.Sampler); break;
            case ParamId.Osc1Waveform: _waveform = (Waveform)(int)value; break;
            case ParamId.Osc1Pitch: _osc1PitchCents = Math.Clamp(value, -2400f, 2400f); break;
            case ParamId.Osc1Mix: _osc1Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.Osc1PulseWidth: _osc1PulseWidth = Math.Clamp(value, 0.05f, 0.95f); break;
            case >= ParamId.Osc2Wave and <= ParamId.Osc3Level:
            {
                int osc = (param - ParamId.Osc2Wave) / 5;
                switch ((param - ParamId.Osc2Wave) % 5)
                {
                    case 0: _oscWave[osc] = (Waveform)Math.Clamp((int)value, 0, (int)Waveform.Square); break;
                    case 1: _oscPitchCents[osc] = Math.Clamp(value, -2400f, 2400f); break;
                    case 2: _oscPulseWidth[osc] = Math.Clamp(value, 0.05f, 0.95f); break;
                    case 3: _oscMod[osc] = (OscMod)Math.Clamp((int)value, 0, (int)OscMod.Ring); break;
                    case 4: _oscLevel[osc] = Math.Clamp(value, 0f, 1f); break;
                }
                break;
            }
            case ParamId.NoiseLevel: _noiseLevel = Math.Clamp(value, 0f, 1f); break;
            case ParamId.NoiseColor: _noiseColor = Math.Clamp(value, 0f, 1f); break;
            case ParamId.Polyphony: _polyphony = Math.Clamp((int)value, 1, VoiceCount); break;
            case ParamId.Unison: _unison = Math.Clamp((int)value, 1, MaxUnison); break;
            case ParamId.UnisonDetune: _unisonDetune = Math.Clamp(value, 0f, 100f); break;
            case ParamId.Drift: _drift = Math.Clamp(value, 0f, 1f); break;
            case ParamId.Glide: _glide = Math.Clamp(value, 0f, 10f); break;
            case ParamId.Legato: _legato = value >= 0.5f; break;
            case ParamId.VelocitySens: _velocitySens = Math.Clamp(value, 0f, 1f); break;
            case ParamId.BendRange: _bendRange = Math.Clamp(value, 0f, 24f); break;
            case ParamId.Osc1Level: _level.Target = Math.Clamp(value, 0f, 1f); break;

            case ParamId.WtTable: _wtTable = Math.Clamp((int)value, 0, _content.Wavetables.Count - 1); break;
            case ParamId.WtPosition: _wtPositionSmoother.Target = Math.Clamp(value, 0f, 1f); break;

            case ParamId.FmAlgorithm: _fm.Algorithm = Math.Clamp((int)value, 0, FmAlgorithms.Count - 1); break;
            case ParamId.FmFeedback: _fm.Feedback = Math.Clamp(value, 0f, 1f); break;
            case >= ParamId.FmRatio1 and <= ParamId.FmRatio4: _fm.Ratio[param - ParamId.FmRatio1] = Math.Clamp(value, 0.01f, 32f); break;
            case >= ParamId.FmLevel1 and <= ParamId.FmLevel4: _fm.Level[param - ParamId.FmLevel1] = Math.Clamp(value, 0f, 1f); break;
            case >= ParamId.FmDecay1 and <= ParamId.FmDecay4: _fm.Decay[param - ParamId.FmDecay1] = Math.Clamp(value, 0.001f, 60f); break;
            case >= ParamId.FmSustain1 and <= ParamId.FmSustain4: _fm.Sustain[param - ParamId.FmSustain1] = Math.Clamp(value, 0f, 1f); break;

            case ParamId.GrSource: _grSource = Math.Max(0, (int)value); break;
            case ParamId.SmpSource: _smpSource = Math.Max(0, (int)value); break;
            case ParamId.SmpStart: _smpStart = Math.Clamp(value, 0f, 1f); break;
            case ParamId.SmpEnd: _smpEnd = Math.Clamp(value, 0f, 1f); break;
            case ParamId.SmpLoop: _smpLoop = value >= 0.5f; break;
            case ParamId.GrPosition: _grPositionSmoother.Target = Math.Clamp(value, 0f, 1f); break;
            case ParamId.GrSize: _grain.Size = Math.Clamp(value, 0.002f, 4f); break;
            case ParamId.GrDensity: _grain.Density = Math.Clamp(value, 0.1f, 500f); break;
            case ParamId.GrSpray: _grain.Spray = Math.Clamp(value, 0f, 1f); break;
            case ParamId.GrScan: _grain.Scan = Math.Clamp(value, -4f, 4f); break;
            case ParamId.GrPitchRandom: _grain.PitchRandom = Math.Clamp(value, 0f, 2400f); break;
            case ParamId.GrShape: _grain.Shape = Math.Clamp(value, 0f, 1f); break;

            case ParamId.AmpAttack: _ampEnv.Attack = Math.Clamp(value, 0f, 60f); break;
            case ParamId.AmpHold: _ampEnv.Hold = Math.Clamp(value, 0f, 60f); break;
            case ParamId.AmpDecay: _ampEnv.Decay = Math.Clamp(value, 0f, 60f); break;
            case ParamId.AmpSustain: _ampEnv.Sustain = Math.Clamp(value, 0f, 1f); break;
            case ParamId.AmpRelease: _ampEnv.Release = Math.Clamp(value, 0f, 60f); break;
            case ParamId.AmpAttackCurve: _ampEnv.AttackCurve = Math.Clamp(value, -1f, 1f); break;
            case ParamId.AmpDecayCurve: _ampEnv.DecayCurve = Math.Clamp(value, -1f, 1f); break;
            case ParamId.AmpReleaseCurve: _ampEnv.ReleaseCurve = Math.Clamp(value, -1f, 1f); break;

            case ParamId.FilterType: _filterType = (FilterType)Math.Clamp((int)value, 0, (int)FilterType.HighPass); break;
            case ParamId.FilterCutoff: _cutoff = Math.Clamp(value, 20f, 20000f); break;
            case ParamId.FilterResonance: _resonance = Math.Clamp(value, 0f, 1f); break;
            case ParamId.FilterDrive: _drive = Math.Clamp(value, 0f, 1f); break;

            case ParamId.ModEnvAttack: _modEnv.Attack = Math.Clamp(value, 0f, 60f); break;
            case ParamId.ModEnvDecay: _modEnv.Decay = Math.Clamp(value, 0f, 60f); break;
            case ParamId.ModEnvSustain: _modEnv.Sustain = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ModEnvRelease: _modEnv.Release = Math.Clamp(value, 0f, 60f); break;

            case >= ParamId.Lfo1Shape and <= ParamId.Lfo3Phase:
            {
                int lfo = (param - ParamId.Lfo1Shape) / 4;
                switch ((param - ParamId.Lfo1Shape) % 4)
                {
                    case 0: _lfoShape[lfo] = (LfoShape)Math.Clamp((int)value, 0, (int)LfoShape.Drift); break;
                    case 1: _lfoRate[lfo] = Math.Clamp(value, 0.001f, 100f); break;
                    case 2: _lfoMode[lfo] = (LfoMode)Math.Clamp((int)value, 0, (int)LfoMode.Retrig); break;
                    case 3: _lfoPhase[lfo] = Math.Clamp(value, 0f, 1f); break;
                }
                break;
            }
            case >= ParamId.Mod1Source and <= ParamId.Mod8Amount:
            {
                int slot = (param - ParamId.Mod1Source) / 3;
                switch ((param - ParamId.Mod1Source) % 3)
                {
                    case 0: _slotSource[slot] = (ModSource)Math.Clamp((int)value, 0, ModMatrix.SourceCount - 1); break;
                    case 1: _slotDest[slot] = (ModDest)Math.Clamp((int)value, 0, ModMatrix.DestCount - 1); break;
                    case 2: _slotAmount[slot] = Math.Clamp(value, -1f, 1f); break;
                }
                break;
            }

            case ParamId.Pan: _pan = Math.Clamp(value, -1f, 1f); break;
            case ParamId.Spread: _spread = Math.Clamp(value, 0f, 1f); break;

            case ParamId.FxChain: FxChain.Decode((int)value, _fxChain); break;
            case ParamId.ChorusMix: _chorus.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DelayMix: _delay.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbMix: _reverb.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ChorusRate: _chorus.Rate = Math.Clamp(value, 0.01f, 10f); break;
            case ParamId.ChorusDepth: _chorus.Depth = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DelayTime:
                _delayFreeTime = Math.Clamp(value, 0.001f, StereoDelay.MaxSeconds);
                if (!_delaySync) _delay.Time = _delayFreeTime;
                break;
            case ParamId.DelaySync:
                _delaySync = value >= 0.5f;
                if (!_delaySync) _delay.Time = _delayFreeTime;
                break;
            case ParamId.DelayDivision: _delayDivision = Math.Clamp((int)value, 0, NoteDivisions.Beats.Length - 1); break;
            case ParamId.Tempo: _tempo = Math.Clamp(value, 20f, 300f); break;
            case ParamId.Swing: _swing = Math.Clamp(value, 0f, 0.5f); break;
            case >= ParamId.Lfo1Sync and <= ParamId.Lfo3Sync: _lfoSync[param - ParamId.Lfo1Sync] = value >= 0.5f; break;
            case >= ParamId.Lfo1Division and <= ParamId.Lfo3Division:
                _lfoDivision[param - ParamId.Lfo1Division] = Math.Clamp((int)value, 0, NoteDivisions.Beats.Length - 1);
                break;
            case ParamId.ArpMode:
                var mode = (ArpMode)Math.Clamp((int)value, 0, (int)ArpMode.Played);
                if (mode == ArpMode.Off && _arpMode != ArpMode.Off) ArpStop(clearKeys: true);
                _arpMode = mode;
                break;
            case ParamId.ArpDivision: _arpDivision = Math.Clamp((int)value, 0, NoteDivisions.Beats.Length - 1); break;
            case ParamId.ArpOctaves: _arpOctaves = Math.Clamp((int)value, 1, 4); break;
            case ParamId.ArpGate: _arpGate = Math.Clamp(value, 0.05f, 1f); break;
            case ParamId.ArpLatch:
                _arpLatch = value >= 0.5f;
                if (!_arpLatch && _arpKeysDown == 0) ArpStop(clearKeys: true); // unlatching with no keys down stops it
                break;
            case ParamId.DelayFeedback: _delay.Feedback = Math.Clamp(value, 0f, 0.95f); break;
            case ParamId.DelayTone: _delay.Tone = Math.Clamp(value, 100f, 20000f); break;
            case ParamId.DelayMode: _delay.Mode = (DelayMode)Math.Clamp((int)value, 0, (int)DelayMode.PingPong); break;
            case ParamId.ReverbDecay: _reverb.Decay = Math.Clamp(value, 0.1f, 60f); break;
            case ParamId.ReverbSize: _reverb.Size = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbDamp: _reverb.Damp = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbPredelay: _reverb.Predelay = Math.Clamp(value, 0f, 0.25f); break;

            case ParamId.TremoloMix: _tremolo.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.TremoloRate:
                _tremoloFreeRate = Math.Clamp(value, 0.01f, 40f);
                if (!_tremoloSync) _tremolo.Rate = _tremoloFreeRate;
                break;
            case ParamId.TremoloSync:
                _tremoloSync = value >= 0.5f;
                if (!_tremoloSync) _tremolo.Rate = _tremoloFreeRate;
                break;
            case ParamId.TremoloDivision: _tremoloDivision = Math.Clamp((int)value, 0, NoteDivisions.Beats.Length - 1); break;
            case ParamId.TremoloShape: _tremolo.Shape = (TremoloShape)Math.Clamp((int)value, 0, (int)TremoloShape.Square); break;
            case ParamId.TremoloWidth: _tremolo.Width = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DriveMix: _driveFx.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DriveGain: _driveFx.Gain = Math.Clamp(value, 0f, 48f); break;
            case ParamId.DriveTone: _driveFx.Tone = Math.Clamp(value, 200f, 20000f); break;
            case ParamId.DriveShape: _driveFx.Shape = (DriveShape)Math.Clamp((int)value, 0, (int)DriveShape.Fold); break;
            case ParamId.PhaserMix: _phaser.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.PhaserRate:
                _phaserFreeRate = Math.Clamp(value, 0.01f, 20f);
                if (!_phaserSync) _phaser.Rate = _phaserFreeRate;
                break;
            case ParamId.PhaserDepth: _phaser.Depth = Math.Clamp(value, 0f, 1f); break;
            case ParamId.PhaserFeedback: _phaser.Feedback = Math.Clamp(value, 0f, 0.9f); break;
            case ParamId.PhaserStages: _phaser.Stages = Math.Clamp((int)value, 2, Phaser.MaxStages); break;
            case ParamId.FlangerMix: _flanger.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.FlangerRate:
                _flangerFreeRate = Math.Clamp(value, 0.01f, 20f);
                if (!_flangerSync) _flanger.Rate = _flangerFreeRate;
                break;
            case ParamId.FlangerDepth: _flanger.Depth = Math.Clamp(value, 0f, 1f); break;
            case ParamId.FlangerFeedback: _flanger.Feedback = Math.Clamp(value, -0.95f, 0.95f); break;
            case ParamId.FlangerDelay: _flanger.Delay = Math.Clamp(value, 0.3f, Flanger.MaxDelayMs); break;
            case ParamId.CrushMix: _crush.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.CrushBits: _crush.Bits = Math.Clamp(value, 1f, 16f); break;
            case ParamId.CrushRate: _crush.Rate = Math.Clamp(value, 100f, SampleRate); break;
            case ParamId.CrushNoise: _crush.Noise = Math.Clamp(value, 0f, 1f); break;
            case ParamId.EqMix: _eq.Mix = Math.Clamp(value, 0f, 1f); break;
            case ParamId.EqLow: _eq.Low = Math.Clamp(value, -15f, 15f); break;
            case ParamId.EqMid: _eq.Mid = Math.Clamp(value, -15f, 15f); break;
            case ParamId.EqMidFreq: _eq.MidFreq = Math.Clamp(value, 40f, 16000f); break;
            case ParamId.EqHigh: _eq.High = Math.Clamp(value, -15f, 15f); break;

            case ParamId.ReverbDiffusion: _reverb.Diffusion = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbWidth: _reverb.Width = Math.Clamp(value, 0f, 1.5f); break;
            case ParamId.ReverbLowCut: _reverb.LowCut = Math.Clamp(value, 0f, 5000f); break;
            case ParamId.ReverbHighCut: _reverb.HighCut = Math.Clamp(value, 200f, 20000f); break;
            case ParamId.ReverbBass: _reverb.Bass = Math.Clamp(value, 0.1f, 4f); break;
            case ParamId.ReverbEarly: _reverb.Early = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbMod: _reverb.Mod = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbModRate: _reverb.ModRate = Math.Clamp(value, 0.01f, 10f); break;
            case ParamId.ReverbShimmer: _reverb.Shimmer = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbDuck: _reverb.Duck = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ReverbFreeze: _reverb.Freeze = value >= 0.5f; break;
            case ParamId.DelayLowCut: _delay.LowCut = Math.Clamp(value, 0f, 5000f); break;
            case ParamId.DelayWidth: _delay.Width = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DelayOffset: _delay.Offset = Math.Clamp(value, -0.5f, 0.5f); break;
            case ParamId.DelayDiffusion: _delay.Diffusion = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DelayDrive: _delay.Drive = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DelayDuck: _delay.Duck = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DelayMod: _delay.Mod = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DelayModRate: _delay.ModRate = Math.Clamp(value, 0.01f, 20f); break;
            case ParamId.ChorusDelay: _chorus.Delay = Math.Clamp(value, 1f, 30f); break;
            case ParamId.ChorusVoices: _chorus.Voices = Math.Clamp((int)value, 1, Chorus.MaxVoices); break;
            case ParamId.ChorusFeedback: _chorus.Feedback = Math.Clamp(value, 0f, 0.9f); break;
            case ParamId.ChorusWidth: _chorus.Width = Math.Clamp(value, 0f, 1f); break;
            case ParamId.ChorusLowCut: _chorus.LowCut = Math.Clamp(value, 0f, 5000f); break;
            case ParamId.TremoloSkew: _tremolo.Skew = Math.Clamp(value, 0.05f, 0.95f); break;
            case ParamId.TremoloSmooth: _tremolo.Smooth = Math.Clamp(value, 0.0005f, 0.2f); break;
            case ParamId.DriveLowCut: _driveFx.LowCut = Math.Clamp(value, 0f, 5000f); break;
            case ParamId.DriveBias: _driveFx.Bias = Math.Clamp(value, 0f, 1f); break;
            case ParamId.DriveOutput: _driveFx.Output = Math.Clamp(value, -24f, 24f); break;
            case ParamId.PhaserFreq: _phaser.Freq = Math.Clamp(value, 20f, 5000f); break;
            case ParamId.PhaserWidth: _phaser.Width = Math.Clamp(value, 0f, 1f); break;
            case ParamId.PhaserSync:
                _phaserSync = value >= 0.5f;
                if (!_phaserSync) _phaser.Rate = _phaserFreeRate;
                break;
            case ParamId.PhaserDivision: _phaserDivision = Math.Clamp((int)value, 0, NoteDivisions.Beats.Length - 1); break;
            case ParamId.FlangerWidth: _flanger.Width = Math.Clamp(value, 0f, 1f); break;
            case ParamId.FlangerTone: _flanger.Tone = Math.Clamp(value, 200f, 20000f); break;
            case ParamId.FlangerLowCut: _flanger.LowCut = Math.Clamp(value, 0f, 5000f); break;
            case ParamId.FlangerSync:
                _flangerSync = value >= 0.5f;
                if (!_flangerSync) _flanger.Rate = _flangerFreeRate;
                break;
            case ParamId.FlangerDivision: _flangerDivision = Math.Clamp((int)value, 0, NoteDivisions.Beats.Length - 1); break;
            case ParamId.CrushJitter: _crush.Jitter = Math.Clamp(value, 0f, 1f); break;
            case ParamId.CrushTone: _crush.Tone = Math.Clamp(value, 200f, 20000f); break;
            case ParamId.EqLowFreq: _eq.LowFreq = Math.Clamp(value, 20f, 2000f); break;
            case ParamId.EqMidQ: _eq.MidQ = Math.Clamp(value, 0.2f, 10f); break;
            case ParamId.EqHighFreq: _eq.HighFreq = Math.Clamp(value, 500f, 18000f); break;
        }
    }

    /// <summary>
    /// Starts a note on UNISON voices: detuned evenly across ±DETUNE/2 and spread evenly
    /// across the stereo field (scaled by SPREAD). Only the first POLY × UNISON voices are
    /// used, so POLY limits how many notes sound at once.
    /// </summary>
    private void StartNote(int note, float velocity, float? glideFrom)
    {
        int unison = _unison;
        int limit = Math.Min(VoiceCount, Math.Max(unison, _polyphony * unison));
        Span<int> picked = stackalloc int[MaxUnison];
        PickVoices(note, unison, limit, picked);

        long started = ++_noteCounter;
        float gain = 1f / MathF.Sqrt(unison);
        for (int u = 0; u < unison; u++)
        {
            ref Voice voice = ref _voices[picked[u]];
            bool fresh = !voice.Amp.IsActive; // a stolen voice keeps oscillator phase so it doesn't click
            if (fresh)
            {
                // Unison copies start at different phases, or they'd sum into one louder voice at first.
                double phase = unison > 1 ? u / (double)unison : 0;
                voice.Analog.Reset(phase);
                voice.Osc2.Reset(phase);
                voice.Osc3.Reset(phase);
                voice.MasterPhase = 0;
                voice.WavetablePhase = phase;
                voice.Filter.Reset();
                voice.LastGain = gain;
                (voice.LastPanL, voice.LastPanR) = (1f, 1f);
            }
            for (int l = 0; l < ModMatrix.LfoCount; l++)
                if (_lfoMode[l] == LfoMode.Retrig) voice.Lfos[l].Reset();
            voice.Fm.Start(resetPhase: fresh);
            voice.SamplePos = double.NaN; // the sampler restarts every note
            voice.Grains.Start(reset: fresh);
            voice.Note = note;
            voice.Velocity = Math.Clamp(velocity, 0f, 1f);
            voice.VelocityGain = 1f - _velocitySens * (1f - voice.Velocity);
            voice.GlideNote = glideFrom ?? note;
            voice.Sustained = false;
            voice.Random = _rng.NextBipolar();
            float position = unison > 1 ? 2f * u / (unison - 1) - 1f : 0f; // −1..1 across the stack
            voice.UnisonCents = position * _unisonDetune * 0.5f;
            voice.SpreadPan = unison > 1 ? position : _rng.NextBipolar();
            voice.UnisonGain = gain;
            voice.StartedAt = started;
            voice.Amp.NoteOn(_ampEnv);
            voice.ModEnv.NoteOn(_modEnv);
        }
    }

    /// <summary>
    /// Fills <paramref name="picked"/> with <paramref name="count"/> distinct voices among the first
    /// <paramref name="limit"/>: voices already playing this note, then idle ones, then the
    /// quietest releasing, then the oldest.
    /// </summary>
    private void PickVoices(int note, int count, int limit, Span<int> picked)
    {
        Span<bool> used = stackalloc bool[VoiceCount];
        for (int k = 0; k < count; k++)
        {
            int best = -1, bestRank = int.MaxValue;
            float bestLevel = float.MaxValue;
            long bestAge = long.MaxValue;
            for (int i = 0; i < limit; i++)
            {
                if (used[i]) continue;
                ref Voice v = ref _voices[i];
                int rank = v.Amp.IsActive && v.Note == note ? 0 : !v.Amp.IsActive ? 1 : !v.Amp.IsGateOn ? 2 : 3;
                bool better = rank < bestRank
                    || (rank == bestRank && rank == 2 && v.Amp.Value < bestLevel)
                    || (rank == bestRank && rank == 3 && v.StartedAt < bestAge);
                if (!better) continue;
                best = i; bestRank = rank; bestLevel = v.Amp.Value; bestAge = v.StartedAt;
            }
            picked[k] = best;
            used[best] = true;
        }
    }

    private int NewestVoice()
    {
        int newest = -1;
        for (int i = 0; i < _voices.Length; i++)
            if (_voices[i].Amp.IsActive && (newest < 0 || _voices[i].StartedAt > _voices[newest].StartedAt)) newest = i;
        return newest;
    }

    /// <summary>Report envelopes, LFOs, grains (newest voice) and output levels to the UI.</summary>
    private void PublishTelemetry()
    {
        Output.Publish(_peakL, _peakR);
        int newest = NewestVoice();

        for (int l = 0; l < ModMatrix.LfoCount; l++)
        {
            if (_lfoMode[l] == LfoMode.Retrig && newest >= 0)
                Lfos.Publish(l, _voices[newest].Lfos[l].Phase, _sources[(int)ModSource.Lfo1 + l]);
            else
                Lfos.Publish(l, _globalLfos[l].Phase, _globalLfoValues[l]);
        }

        if (newest < 0)
        {
            AmpEnvelope.Publish(EnvelopeStage.Idle, 0f, 0f);
            ModEnvelope.Publish(EnvelopeStage.Idle, 0f, 0f);
            Grains.Publish([], []);
            return;
        }

        ref Voice v = ref _voices[newest];
        AmpEnvelope.Publish(v.Amp.Stage, v.Amp.Progress, v.Amp.Value);
        ModEnvelope.Publish(v.ModEnv.Stage, v.ModEnv.Progress, v.ModEnv.Value);

        if (_model == OscModel.Sampler && _content.Samples.Get(v.SampleIndex) is { Data.Length: > 0 } smp && !double.IsNaN(v.SamplePos))
            SamplerPlayback.Publish((float)(v.SamplePos / smp.Data.Length));
        else
            SamplerPlayback.Stop();

        int count = 0;
        if (_model == OscModel.Granular && _content.Samples.Get(_grSource) is { } src)
            count = v.Grains.Snapshot(src.Data.Length, _monitorPositions, _monitorAmplitudes);
        Grains.Publish(_monitorPositions.AsSpan(0, count), _monitorAmplitudes.AsSpan(0, count));
    }
}
