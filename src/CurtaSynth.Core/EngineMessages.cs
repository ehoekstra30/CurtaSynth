namespace CurtaSynth.Core;

/// <summary>Parameters the UI can set on the engine. Grows as modules are added.</summary>
public enum ParamId
{
    OscModel,     // OscModel
    Osc1Waveform, // Waveform (Analog model)
    Osc1Pitch,    // cents, ±2400 (patches from before OSC 2/3 stored this as "Osc1Fine")
    Osc1Level,    // 0..1 master output volume (OUTPUT page)

    // Wavetable model
    WtTable,      // index into the wavetable bank
    WtPosition,   // 0..1 through the table's frames

    // FM model: 4 operators. Per-operator ids are consecutive (op 1..4).
    FmAlgorithm,  // 0..FmAlgorithms.Count-1
    FmFeedback,   // 0..1, operator 4 self-modulation
    FmRatio1, FmRatio2, FmRatio3, FmRatio4,         // frequency multiple of the note
    FmLevel1, FmLevel2, FmLevel3, FmLevel4,         // 0..1: output level (carriers) or mod depth (modulators)
    FmDecay1, FmDecay2, FmDecay3, FmDecay4,         // seconds to fall toward sustain
    FmSustain1, FmSustain2, FmSustain3, FmSustain4, // 0..1

    // Granular model
    GrSource,     // index into the sample bank
    GrPosition,   // 0..1 through the source
    GrSize,       // grain length, seconds
    GrDensity,    // grains per second
    GrSpray,      // 0..1 random position offset, as a fraction of the source
    GrScan,       // play-position speed: 1 = real time, 0 = frozen, negative = backwards
    GrPitchRandom,// cents of random detune per grain
    GrShape,      // 0 = smooth (Hann) .. 1 = nearly square

    // Amplitude envelope. Times in seconds, sustain 0..1, curves -1..+1 (see EnvelopeCurve).
    AmpAttack,
    AmpHold,
    AmpDecay,
    AmpSustain,
    AmpRelease,
    AmpAttackCurve,
    AmpDecayCurve,
    AmpReleaseCurve,

    // Filter (per voice)
    FilterType,      // FilterType
    FilterCutoff,    // Hz
    FilterResonance, // 0..1
    FilterDrive,     // 0..1

    // Modulation envelope (per voice). Times in seconds, sustain 0..1.
    ModEnvAttack,
    ModEnvDecay,
    ModEnvSustain,
    ModEnvRelease,

    // LFOs: 4 consecutive ids per LFO (shape, rate Hz, LfoMode, phase 0..1).
    Lfo1Shape, Lfo1Rate, Lfo1Mode, Lfo1Phase,
    Lfo2Shape, Lfo2Rate, Lfo2Mode, Lfo2Phase,
    Lfo3Shape, Lfo3Rate, Lfo3Mode, Lfo3Phase,

    // Mod matrix: 3 consecutive ids per slot (ModSource, ModDest, amount -1..+1).
    Mod1Source, Mod1Dest, Mod1Amount,
    Mod2Source, Mod2Dest, Mod2Amount,
    Mod3Source, Mod3Dest, Mod3Amount,
    Mod4Source, Mod4Dest, Mod4Amount,
    Mod5Source, Mod5Dest, Mod5Amount,
    Mod6Source, Mod6Dest, Mod6Amount,
    Mod7Source, Mod7Dest, Mod7Amount,
    Mod8Source, Mod8Dest, Mod8Amount,

    // Voice placement
    Pan,             // -1..+1
    Spread,          // 0..1: random per-note (or per-grain) stereo placement

    // Effects
    FxChain,         // FxChain.Encode of the effect order (stored in patches by name, e.g. "DRIVE, ..., REVERB")
    ChorusMix, DelayMix, ReverbMix, // 0..1
    ChorusRate,      // Hz
    ChorusDepth,     // 0..1
    DelayTime,       // seconds
    DelayFeedback,   // 0..0.95
    DelayTone,       // Hz, low-pass in the feedback path
    DelayMode,       // DelayMode
    ReverbDecay,     // seconds (RT60)
    ReverbSize,      // 0..1
    ReverbDamp,      // 0..1
    ReverbPredelay,  // seconds

    // Oscillator section: OSC 1 mix level and pulse width, OSC 2/3, noise.
    Osc1Mix,         // 0..1 OSC 1 level into the mixer
    Osc1PulseWidth,  // 0.05..0.95 (Analog model, square wave)
    Osc2Wave, Osc2Pitch, Osc2PulseWidth, Osc2Mod, Osc2Level, // Waveform, cents ±2400, 0.05..0.95, OscMod, 0..1
    Osc3Wave, Osc3Pitch, Osc3PulseWidth, Osc3Mod, Osc3Level,
    NoiseLevel,      // 0..1
    NoiseColor,      // 0 = white .. 1 = dark

    // Voicing
    Polyphony,       // 1..16 notes
    Unison,          // 1..8 voices per note
    UnisonDetune,    // cents between the outermost unison voices
    Drift,           // 0..1 analog pitch wander

    // Playing
    Glide,           // seconds (0 = off)
    Legato,          // 0/1: with POLY 1, overlapping notes don't retrigger and only they glide
    VelocitySens,    // 0..1: how much velocity changes level
    BendRange,       // semitones

    // Clock and arpeggiator
    Tempo,           // BPM
    Swing,           // 0..0.5: every second step longer by this fraction (and the next shorter)
    ArpMode,         // ArpMode
    ArpDivision,     // index into NoteDivisions
    ArpOctaves,      // 1..4
    ArpGate,         // 0.05..1 of a step
    ArpLatch,        // 0/1

    // Tempo sync: per LFO and for the delay (division = index into NoteDivisions)
    Lfo1Sync, Lfo2Sync, Lfo3Sync,
    Lfo1Division, Lfo2Division, Lfo3Division,
    DelaySync,
    DelayDivision,

    // Macros: UI-side (they offset other parameters' values); stored in patches, ignored by the engine.
    Macro1, Macro2, Macro3, Macro4, // 0..1
    Macro1Target1, Macro1Target2, Macro1Target3, Macro1Target4, Macro1Depth1, Macro1Depth2, Macro1Depth3, Macro1Depth4,
    Macro2Target1, Macro2Target2, Macro2Target3, Macro2Target4, Macro2Depth1, Macro2Depth2, Macro2Depth3, Macro2Depth4,
    Macro3Target1, Macro3Target2, Macro3Target3, Macro3Target4, Macro3Depth1, Macro3Depth2, Macro3Depth3, Macro3Depth4,
    Macro4Target1, Macro4Target2, Macro4Target3, Macro4Target4, Macro4Depth1, Macro4Depth2, Macro4Depth3, Macro4Depth4,

    // Sampler model
    SmpSource,       // index into the sample bank (stored in patches by name)
    SmpStart,        // 0..1 of the sample
    SmpEnd,          // 0..1; before START = play backwards
    SmpLoop,         // 0/1

    // More effects (see FxChain). Each MIX at 0 bypasses the effect.
    TremoloMix,      // 0..1 depth
    TremoloRate,     // Hz
    TremoloShape,    // TremoloShape
    TremoloWidth,    // 0..1: right channel's phase offset, 1 = auto-pan
    TremoloSync,     // 0/1
    TremoloDivision, // index into NoteDivisions (one cycle)
    DriveMix,        // 0..1 crossfade
    DriveGain,       // dB, 0..36
    DriveTone,       // Hz, low-pass after the shaper
    DriveShape,       // DriveShape
    PhaserMix,       // 0..1
    PhaserRate,      // Hz
    PhaserDepth,     // 0..1
    PhaserFeedback,  // 0..0.9
    PhaserStages,    // 2..12 all-pass stages
    FlangerMix,      // 0..1
    FlangerRate,     // Hz
    FlangerDepth,    // 0..1
    FlangerFeedback, // -0.95..0.95
    FlangerDelay,    // ms, 0.3..10
    CrushMix,        // 0..1 crossfade
    CrushBits,       // 1..16
    CrushRate,       // Hz, sample-and-hold rate
    CrushNoise,      // 0..1 hiss
    EqMix,           // 0..1 amount (scales the gains)
    EqLow,           // dB ±15, shelf at EqLowFreq
    EqMid,           // dB ±15, peak at EqMidFreq
    EqMidFreq,       // Hz
    EqHigh,          // dB ±15, shelf at EqHighFreq

    // Fine tuning for the effects. Every default is neutral: patches from before these sound the same.
    ReverbDiffusion, // 0..1 input smearing
    ReverbWidth,     // 0..1.5, 1 = natural
    ReverbLowCut,    // Hz into the reverb, 0 = off
    ReverbHighCut,   // Hz into the reverb, 20000 = off
    ReverbBass,      // 0.25..2 x the decay time, below 250 Hz
    ReverbEarly,     // 0..1 early reflections
    ReverbMod,       // 0..1 movement in the tail
    ReverbModRate,   // Hz
    ReverbShimmer,   // 0..1 octave-up tail
    ReverbDuck,      // 0..1
    ReverbFreeze,    // 0/1: hold the tail, ignore new input
    DelayLowCut,     // Hz, high-pass in the feedback path, 0 = off
    DelayWidth,      // 0..1
    DelayOffset,     // -0.5..+0.5: right side's time relative to the left
    DelayDiffusion,  // 0..1
    DelayDrive,      // 0..1 saturation in the feedback path
    DelayDuck,       // 0..1
    DelayMod,        // 0..1 tape wobble
    DelayModRate,    // Hz
    ChorusDelay,     // ms, 2..30
    ChorusVoices,    // 1..3 per side
    ChorusFeedback,  // 0..0.9
    ChorusWidth,     // 0..1: right LFO offset, 1 = half a cycle
    ChorusLowCut,    // Hz, 0 = off
    TremoloSkew,     // 0.05..0.95: share of the cycle that is loud
    TremoloSmooth,   // seconds
    DriveLowCut,     // Hz before the shaper, 0 = off
    DriveBias,       // 0..1
    DriveOutput,     // dB on the driven signal
    PhaserFreq,      // Hz, bottom of the sweep
    PhaserWidth,     // 0..1
    PhaserSync,      // 0/1
    PhaserDivision,  // index into NoteDivisions (one cycle)
    FlangerWidth,    // 0..1
    FlangerTone,     // Hz, low-pass in the feedback path, 20000 = off
    FlangerLowCut,   // Hz, 0 = off
    FlangerSync,     // 0/1
    FlangerDivision, // index into NoteDivisions (one cycle)
    CrushJitter,     // 0..1 uneven hold times
    CrushTone,       // Hz, low-pass, 20000 = off
    EqLowFreq,       // Hz, low shelf
    EqMidQ,          // 0.3..6
    EqHighFreq,      // Hz, high shelf
}

public enum TremoloShape
{
    Sine,
    Triangle,
    Square,
}

public enum DriveShape
{
    Soft, // tanh
    Hard, // clip
    Tube, // asymmetric: even harmonics
    Fold, // sine wavefolder
}

public enum OscModel
{
    Analog,
    Wavetable,
    Fm,
    Granular,
    Sampler,
}

public enum FilterType
{
    LowPass12,
    LowPass24,
    BandPass,
    HighPass,
}

public enum LfoShape
{
    Sine,
    Triangle,
    RampUp,
    RampDown,
    Square,
    SampleHold,
    Drift,       // smooth random wander
}

public enum LfoMode
{
    Free,   // one shared LFO for all voices, never restarts
    Retrig, // each note gets its own LFO, restarted at note on
}

public enum ArpMode
{
    Off,
    Up,
    Down,
    UpDown,
    Random,
    Played, // in the order the keys went down
}

public enum DelayMode
{
    Stereo,
    PingPong,
}

/// <summary>How OSC 2 / OSC 3 interact with OSC 1.</summary>
public enum OscMod
{
    Off,
    Sync, // hard sync: restart with every OSC 1 cycle
    Ring, // ring modulation: multiplied by OSC 1
}

public enum Waveform
{
    Sine,
    Triangle,
    Saw,
    Square,
}

public enum EngineCommandType
{
    SetParam,
    NoteOn,
    NoteOff,
    AllNotesOff,
    PitchBend,   // Value −1..1
    ModWheel,    // Value 0..1
    Aftertouch,  // Value 0..1 (channel pressure)
    Sustain,     // Value ≥ 0.5 = pedal down
}

/// <summary>UI → engine message. Plain struct so it can travel through <see cref="SpscQueue{T}"/>.</summary>
public readonly record struct EngineCommand(EngineCommandType Type, ParamId Param = default, int Note = 0, float Value = 0f)
{
    public static EngineCommand Set(ParamId param, float value) => new(EngineCommandType.SetParam, param, Value: value);
    public static EngineCommand NoteOn(int note, float velocity = 1f) => new(EngineCommandType.NoteOn, Note: note, Value: velocity);
    public static EngineCommand NoteOff(int note) => new(EngineCommandType.NoteOff, Note: note);
    public static EngineCommand AllNotesOff() => new(EngineCommandType.AllNotesOff);
    public static EngineCommand Controller(EngineCommandType type, float value) => new(type, Value: value);
}

/// <summary>Initial parameter values, shared so the engine and UI start in agreement.</summary>
public static class EngineDefaults
{
    public const OscModel Model = OscModel.Analog;
    public const Waveform Osc1Waveform = Waveform.Saw;

    public const float WtPosition = 0f;

    public const int FmAlgorithm = 0;
    public const float FmFeedback = 0f;
    public static readonly float[] FmRatio = [1f, 2f, 1f, 1f];
    public static readonly float[] FmLevel = [1f, 0.45f, 0f, 0f];
    public static readonly float[] FmDecay = [2f, 0.8f, 0.5f, 0.5f];
    public static readonly float[] FmSustain = [0.8f, 0.2f, 0.5f, 0.5f];

    public const float SmpEnd = 1f;

    public const float GrPosition = 0.3f;
    public const float GrSize = 0.12f;
    public const float GrDensity = 30f;
    public const float GrSpray = 0.05f;
    public const float GrScan = 0f;
    public const float GrPitchRandom = 0f;
    public const float GrShape = 0.3f;
    public const float Osc1Pitch = 0f;
    public const float Osc1Mix = 1f;
    public const float PulseWidth = 0.5f;
    public const Waveform OtherOscWave = Waveform.Saw;
    public const float NoiseColor = 0f;
    public const int Polyphony = 8;
    public const int Unison = 1;
    public const float UnisonDetune = 20f;
    public const float Drift = 0f;
    public const float Glide = 0f;
    public const float VelocitySens = 0.5f;
    public const float BendRange = 2f;
    public const float Tempo = 120f;
    public const int ArpDivision = 12;   // 1/16
    public const float ArpGate = 0.5f;
    public const int LfoDivision = 6;    // 1/4
    public const int DelayDivision = 9;  // 1/8 dotted
    public const float Osc1Level = 0.5f;

    public const float AmpAttack = 0.005f;
    public const float AmpHold = 0f;
    public const float AmpDecay = 0.3f;
    public const float AmpSustain = 0.7f;
    public const float AmpRelease = 0.3f;
    public const float AmpAttackCurve = 0.3f;
    public const float AmpDecayCurve = 0.6f;
    public const float AmpReleaseCurve = 0.6f;

    public const FilterType Filter = FilterType.LowPass12;
    public const float FilterCutoff = 20000f;
    public const float FilterResonance = 0f;
    public const float FilterDrive = 0f;

    public const float ModEnvAttack = 0.01f;
    public const float ModEnvDecay = 0.5f;
    public const float ModEnvSustain = 0f;
    public const float ModEnvRelease = 0.5f;

    public static readonly LfoShape[] LfoShapes = [LfoShape.Sine, LfoShape.Triangle, LfoShape.Drift];
    public static readonly float[] LfoRates = [5f, 0.25f, 0.05f];
    public const LfoMode LfoMode = Core.LfoMode.Free;

    /// <summary>Starting matrix: useful routings pre-wired at zero amount, so turning AMOUNT up just works.</summary>
    public static readonly (ModSource Source, ModDest Dest)[] ModSlots =
    [
        (ModSource.ModEnv, ModDest.Cutoff),
        (ModSource.Lfo1, ModDest.Pitch),
        (ModSource.Note, ModDest.Cutoff),
        (ModSource.Lfo2, ModDest.Level),
        (ModSource.Lfo3, ModDest.WtPosition),
        (ModSource.Lfo3, ModDest.GrPosition),
        (ModSource.None, ModDest.None),
        (ModSource.None, ModDest.None),
    ];

    public const float Pan = 0f;
    public const float Spread = 0f;

    public static readonly int FxChain = Core.FxChain.Encode(Core.FxChain.Default);
    public const float ChorusMix = 0f, DelayMix = 0f, ReverbMix = 0f;
    public const float ChorusRate = 0.6f, ChorusDepth = 0.5f;
    public const float DelayTime = 0.375f, DelayFeedback = 0.4f, DelayTone = 6000f;
    public const DelayMode Delay = Core.DelayMode.PingPong;
    public const float ReverbDecay = 3f, ReverbSize = 0.7f, ReverbDamp = 0.4f, ReverbPredelay = 0.02f;
    public const float TremoloRate = 4f, TremoloWidth = 0f;
    public const int TremoloDivision = 12; // 1/16
    public const float DriveGain = 12f, DriveTone = 8000f;
    public const float PhaserRate = 0.3f, PhaserDepth = 0.6f, PhaserFeedback = 0.5f;
    public const int PhaserStages = 6;
    public const float FlangerRate = 0.2f, FlangerDepth = 0.7f, FlangerFeedback = 0.5f, FlangerDelay = 4f;
    public const float CrushBits = 8f, CrushRate = 12000f, CrushNoise = 0f;
    public const float EqMidFreq = 1000f;

    // Neutral: the effects as they were before these settings existed.
    public const float ReverbDiffusion = 0.8f, ReverbWidth = 1f, ReverbHighCut = 20000f, ReverbBass = 1f;
    public const float ReverbMod = 0.25f, ReverbModRate = 0.37f;
    public const float DelayWidth = 1f, DelayModRate = 0.5f;
    public const float ChorusDelay = 12f, ChorusWidth = 0.5f;
    public const int ChorusVoices = 1;
    public const float TremoloSkew = 0.5f, TremoloSmooth = 0.002f;
    public const float PhaserFreq = 200f, PhaserWidth = 0.5f, FlangerWidth = 0.5f, FlangerTone = 20000f;
    public const int SweepDivision = 3; // 1 bar: PHASER and FLANGER when synced
    public const float CrushTone = 20000f;
    public const float EqLowFreq = 150f, EqMidQ = 0.9f, EqHighFreq = 5000f;
}

public static class Tuning
{
    /// <summary>MIDI note 69 = A4.</summary>
    public const int A4 = 69;
    public const float StandardA4Hz = 440f;

    private static float _a4Hz = StandardA4Hz;

    /// <summary>
    /// Reference pitch of A4 (SETTINGS > TUNING). A machine setting, not part of patches; read
    /// by the engine every block, so a change is heard straight away.
    /// </summary>
    public static float A4Hz
    {
        get => Volatile.Read(ref _a4Hz);
        set => Volatile.Write(ref _a4Hz, Math.Clamp(value, 400f, 480f));
    }

    public static float NoteToHz(float note) => A4Hz * MathF.Pow(2f, (note - A4) / 12f);

    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    public static string NoteName(int note) => $"{Names[((note % 12) + 12) % 12]}{note / 12 - 1}";
}
